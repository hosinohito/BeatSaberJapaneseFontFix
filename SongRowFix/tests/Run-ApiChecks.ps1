param(
 [Parameter(Mandatory=$true)][string]$LegacyDll,
 [Parameter(Mandatory=$true)][string]$AdaptiveDll,
 [Parameter(Mandatory=$true)][string]$IPAReference,
 [Parameter(Mandatory=$true)][string]$TempDir
)
$ErrorActionPreference='Stop'
$env:TEMP=$TempDir;$env:TMP=$TempDir
$null=[Reflection.Assembly]::LoadFrom($IPAReference)
Add-Type -TypeDefinition @"
using System;
namespace TMPro {public static class TMP_Settings {public static int missingGlyphCharacter=>0x25A1;}}
public struct ProcChar {public uint unicode;public int stringIndex,length;}
public class LegacyTMP {
 public ProcChar[] m_TextParsingBuffer=new ProcChar[0];public bool m_isInputParsingRequired;public string value;public int count;
 public void SetText(string s){value=s;}public void ForceMeshUpdate(){count++;}
}
public class AdaptiveTMP {
 public ProcChar[] m_TextProcessingArray=new ProcChar[0];public string value;public bool sync,force,active;public int count;
 public void SetText(string s,bool b){value=s;sync=b;}public void ForceMeshUpdate(bool a,bool f){active=a;force=f;count++;}
}
public class UnsupportedTMP {public string text; public void SetText(string s){}}
public interface IPreviewBeatmapLevel{}
public class BeatmapLevel{}
public class OldCell {public void SetDataFromLevelAsync(IPreviewBeatmapLevel x,bool a,bool b,bool c){}}
public class MidCell {public void SetDataFromLevelAsync(BeatmapLevel x,bool a,bool b,bool c){}}
public class NewCell {public void SetDataFromLevelAsync(BeatmapLevel x,bool a,bool b,bool c,bool d){}}
public class WrongCell {public void SetDataFromLevelAsync(string x,bool a,bool b,bool c){}}
public class AmbigCell {public void SetDataFromLevelAsync(BeatmapLevel x,bool a,bool b,bool c){}public void SetDataFromLevelAsync(BeatmapLevel x,bool a,bool b,bool c,bool d){}}
public class Element {public uint unicode;}
public class CharInfo {public Element textElement;public int index,stringLength;public char character;}
public class TextInfo {public int characterCount;public CharInfo[] characterInfo;}
public class MappingLegacy {public ProcChar[] m_TextParsingBuffer;public TextInfo textInfo;}
public class MappingModern {public ProcChar[] m_TextProcessingArray;public TextInfo textInfo;}
"@
$flags=[Reflection.BindingFlags]'Static,NonPublic'
$n=0
function Check($ok,$why){if(!$ok){throw $why};$script:n++}
foreach($dll in @($LegacyDll,$AdaptiveDll)){
 $a=[Reflection.Assembly]::Load([IO.File]::ReadAllBytes($dll))
 Check ($a.GetName().Name-eq'SongRowFix') 'assembly rename'
 $t=$a.GetType('SongRowFix.Plugin',$true)
 $legacy=$t.GetMethod('HasLegacyShape',$flags);$modern=$t.GetMethod('HasModernShape',$flags);$bind=$t.GetMethod('FindBinding',$flags);$generate=$t.GetMethod('GenerateFromText',$flags)
 Check ($legacy.Invoke($null,@([LegacyTMP])) -and !$modern.Invoke($null,@([LegacyTMP]))) 'legacy profile'
 Check ($modern.Invoke($null,@([AdaptiveTMP])) -and !$legacy.Invoke($null,@([AdaptiveTMP]))) 'adaptive profile'
 Check (!$legacy.Invoke($null,@([UnsupportedTMP])) -and !$modern.Invoke($null,@([UnsupportedTMP]))) 'unsupported profiles refused'
 foreach($pair in @(@([OldCell],4),@([MidCell],4),@([NewCell],5))){
  $m=$bind.Invoke($null,@($pair[0]));Check ($m-ne$null -and $m.GetParameters().Length-eq$pair[1]) 'binding API group'
 }
 Check ($null-eq$bind.Invoke($null,@([WrongCell]))) 'unrelated signature refused'
 Check ($null-eq$bind.Invoke($null,@([AmbigCell]))) 'ambiguous overload refused'
 $l=[LegacyTMP]::new();[void]$generate.Invoke($null,@($l,'old'));Check ($l.value-eq'old' -and $l.m_isInputParsingRequired -and $l.count-eq1) 'legacy explicit parse'
 $m=[AdaptiveTMP]::new();[void]$generate.Invoke($null,@($m,'new'));Check ($m.value-eq'new' -and $m.sync -and $m.force -and !$m.active -and $m.count-eq1) 'modern forced reparse'
 $ci=[CharInfo]::new();$ci.index=0;$ci.stringLength=2;$ci.textElement=[Element]::new();$ci.textElement.unicode=0x25A1
 $ti=[TextInfo]::new();$ti.characterCount=1;$ti.characterInfo=[CharInfo[]]@($ci)
 $raw=[char]::ConvertFromUtf32(0x121AE)
 $u=[ProcChar]::new();$u.unicode=0x25A1;$u.stringIndex=0;$u.length=2
 $map=[MappingLegacy]::new();$map.textInfo=$ti;$map.m_TextParsingBuffer=[ProcChar[]]@($u)
 $check=$t.GetMethod('ValidateGlyphMapping',$flags);$args2=[object[]]@($map,$raw,0);Check ($check.Invoke($null,$args2) -and $args2[2]-eq1) 'legacy default missing glyph source map'
 $u.unicode=0x121AE;$map2=[MappingModern]::new();$map2.textInfo=$ti;$map2.m_TextProcessingArray=[ProcChar[]]@($u)
 $args2=[object[]]@($map2,$raw,0);Check ($check.Invoke($null,$args2) -and $args2[2]-eq1) 'modern source retained replacement'
 $args2=[object[]]@($map2,'ZZ',0);Check (!$check.Invoke($null,$args2)) 'unrelated old title rejected'
 $resource=$a.GetManifestResourceStream('SongRowFix.manifest.json');$reader=[IO.StreamReader]::new($resource);$manifest=$reader.ReadToEnd()|ConvertFrom-Json;$reader.Dispose()
 Check ($manifest.id-eq'SongRowFix' -and $manifest.version-eq'0.1.0-alpha.1' -and $manifest.conflictsWith.DotSongRowFix-eq'>=0.0.1') 'manifest and old conflict'
 Check (@($a.GetReferencedAssemblies()|Where-Object Name -notin @('IPA.Loader','mscorlib','System','System.Core')).Count-eq0) 'no external game reference'
}
"SONGROW_API_PASS assertions=$n"
