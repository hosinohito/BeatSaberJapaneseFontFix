using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using TMPro;
using UnityEditor;
using UnityEngine;
using UnityEngine.TextCore.LowLevel;

public static class SongRowOverflowProbe
{
    static BindingFlags Flags=BindingFlags.Instance|BindingFlags.Static|BindingFlags.Public|BindingFlags.NonPublic;
    static int assertions,failures,repairs,healthy,shortens;
    static Type pluginType; static object plugin;
    sealed class Level {public string songName{get;set;} public string levelID{get;set;}}
    sealed class Cell {public TextMeshProUGUI _songNameText;}
    static void Need(bool yes,string label){if(!yes)throw new Exception(label);assertions++;}
    static void Set(Type t,object o,string name,object v){var f=t.GetField(name,Flags);if(f==null)throw new MissingFieldException(name);f.SetValue(o,v);}
    static TMP_FontAsset Make(string n,string family)
    {
        string file=Font.GetPathsToOSFonts().FirstOrDefault(x=>Path.GetFileName(x).Equals(family=="Arial"?"arial.ttf":"msgothic.ttc",StringComparison.OrdinalIgnoreCase));
        var source=!string.IsNullOrEmpty(file)?new Font(file):Font.CreateDynamicFontFromOSFont(family,52);
        Debug.Log("ROW_PROBE_FONT "+family+" file="+(file==null?"none":Path.GetFileName(file))+" name="+source.name);
        var a=TMP_FontAsset.CreateFontAsset(source,52,6,GlyphRenderMode.SDFAA,1024,1024,AtlasPopulationMode.Dynamic);
        if(a==null)throw new Exception("fixture font unavailable");
        a.name=n;
        return a;
    }
    static bool Pack(TMP_FontAsset a,uint cp)
    {
        if(a.characterLookupTable.ContainsKey(cp))return true;
        var m=typeof(TMP_FontAsset).GetMethod("TryAddCharacterInternal",Flags,null,new[]{typeof(uint),typeof(TMP_Character).MakeByRefType()},null);
        return (bool)m.Invoke(a,new object[]{cp,null});
    }
    static void FaceScale(TMP_FontAsset a,float scale)
    {
        var f=a.faceInfo;f.scale=scale;typeof(TMP_FontAsset).GetProperty("faceInfo").GetSetMethod(true).Invoke(a,new object[]{f});
    }
    static void Bind(string m,Cell c,Level l)
    {pluginType.GetMethod(m,Flags).Invoke(plugin,new object[]{c,new object[]{l,false,false,false}});}
    static void Generate(TextMeshProUGUI t)
    {
        t.ForceMeshUpdate();
        pluginType.GetMethod("Generated",Flags).Invoke(plugin,new object[]{t});
        pluginType.GetMethod("OnCanvas",Flags).Invoke(plugin,null);
    }
    static Tuple<float,float> Bounds(TextMeshProUGUI t)
    {
        float x0=float.PositiveInfinity,x1=float.NegativeInfinity,y0=float.PositiveInfinity,y1=float.NegativeInfinity;
        for(int i=0;i<t.textInfo.characterCount;i++)
        {
            var c=t.textInfo.characterInfo[i];if(!c.isVisible)continue;
            x0=Math.Min(x0,c.bottomLeft.x);x1=Math.Max(x1,c.topRight.x);
            y0=Math.Min(y0,c.bottomLeft.y);y1=Math.Max(y1,c.topRight.y);
        }
        return Tuple.Create(x1-x0,y1-y0);
    }
    static string Parsed(TextMeshProUGUI t)
    {return new string(t.textInfo.characterInfo.Take(t.textInfo.characterCount).Select(c=>c.character).ToArray()).TrimEnd();}
    static void Verify(TMP_FontAsset main,TMP_FontAsset fallback,string title,float scale,float height,int i)
    {
        FaceScale(fallback,scale);
        var canvas=new GameObject("Canvas",typeof(RectTransform),typeof(Canvas));
        try
        {
            var go=new GameObject("Row",typeof(RectTransform));go.transform.SetParent(canvas.transform,false);
            var t=go.AddComponent<TextMeshProUGUI>();
            t.font=main;t.rectTransform.sizeDelta=new Vector2(37.72f,height);t.fontSize=4f;
            t.enableAutoSizing=false;t.fontSizeMin=18;t.enableWordWrapping=false;
            t.overflowMode=TextOverflowModes.Ellipsis;t.alignment=TextAlignmentOptions.Left;
            string old="Previous English row";
            t.text=old;t.ForceMeshUpdate();
            Need(t.textInfo.characterCount>0,"old mesh fixture exists");
            var level=new Level{songName=title,levelID=i.ToString()};
            var cell=new Cell{_songNameText=t};
            string raw=title+" <size=80%></size>";
            t.text=raw;
            Bind("After",cell,level);
            t.ForceMeshUpdate();
            int before=t.textInfo.characterCount;
            var oldBounds=Bounds(t);
            bool zero=before==0;
            if(zero)failures++;else healthy++;
            pluginType.GetMethod("Generated",Flags).Invoke(plugin,new object[]{t});
            pluginType.GetMethod("OnCanvas",Flags).Invoke(plugin,null);
            var b=Bounds(t);
            var parsed=Parsed(t);
            Debug.Log("ROW_PROBE case="+i+" scale="+scale.ToString("R")+" row=37.72x"+height.ToString("R")+" before="+before+
                " after="+t.textInfo.characterCount+" width="+b.Item1.ToString("R")+" height="+b.Item2.ToString("R")+" size="+t.fontSize.ToString("R")+
                " correct="+(parsed==title||title.StartsWith(parsed.TrimEnd('\u2026','.'),StringComparison.Ordinal))+" overflow="+t.overflowMode);
            if(zero)
            {
                Need(t.textInfo.characterCount>0,"repaired current glyphs "+i);
                Need(parsed==title||title.StartsWith(parsed.TrimEnd('\u2026','.'),StringComparison.Ordinal),"correct title/prefix "+i);
                Need(b.Item1<=37.721f&&b.Item2<=height+0.001f&&b.Item1>0&&b.Item2>0,"glyph extent fits both dimensions "+i);
                Need(t.textInfo.meshInfo.Any(m=>m.vertexCount>0),"actual generated mesh "+i);
                if(parsed!=title)shortens++;
                repairs++;
            }
            else
            {
                Need(t.overflowMode==TextOverflowModes.Ellipsis&&t.text==raw&&Math.Abs(t.fontSize-4f)<0.0001f,"healthy no-op "+i);
            }
            Bind("Before",cell,new Level{songName=old,levelID="next"+i});
            Need(t.overflowMode==TextOverflowModes.Ellipsis&&Math.Abs(t.fontSize-4f)<0.0001f&&!t.enableAutoSizing&&!t.enableWordWrapping,"settings restored "+i);
            t.text=old;t.ForceMeshUpdate();
            Need(t.textInfo.characterCount>0,"healthy rebind "+i);
        }
        finally{UnityEngine.Object.DestroyImmediate(canvas);}
    }
    static void VerifySpecial(TMP_FontAsset main,TMP_FontAsset fallback)
    {
        FaceScale(fallback,3);
        // Known unavailable supplementary hieroglyphs, runes, symbols and subtitle.
        string title=char.ConvertFromUtf32(0x121AE)+char.ConvertFromUtf32(0x12151)+new string('\u16c3',7)+"\u2752\u2751"+new string('\u16c3',7)+char.ConvertFromUtf32(0x12151)+char.ConvertFromUtf32(0x121F8)+" +++";
        string raw=title+" <size=80%>(Short Ver.)</size>";
        var canvas=new GameObject("Canvas special",typeof(RectTransform),typeof(Canvas));
        try
        {
            var go=new GameObject("Row special",typeof(RectTransform));go.transform.SetParent(canvas.transform,false);
            var t=go.AddComponent<TextMeshProUGUI>();t.font=main;t.rectTransform.sizeDelta=new Vector2(37.72f,5.74f);t.fontSize=4;
            t.enableAutoSizing=false;t.enableWordWrapping=false;t.overflowMode=TextOverflowModes.Overflow;t.alignment=TextAlignmentOptions.Left;
            t.text=raw;t.ForceMeshUpdate();
            object[] m={t,raw,0};
            var check=pluginType.GetMethod("ValidateGlyphMapping",Flags);
            bool mapped=(bool)check.Invoke(null,m);int replacements=(int)m[2];
            Debug.Log("SPECIAL_MAP "+mapped+" replacements="+replacements+" count="+t.textInfo.characterCount+" rawUnits="+raw.Length);
            Need(mapped&&replacements>0,"actual TMP mapping accepts only its own missing placeholders and supplementary source");
            Need(!(bool)check.Invoke(null,new object[]{t,"an unrelated previous title",0}),"actual mapping rejects wrong previous input");
            // With a real generated mesh first, force the same zero-character entry if
            // synthetic fonts happen to avoid the exact game's ellipsis failure.
            t.overflowMode=TextOverflowModes.Ellipsis;
            t.text="Previous English row";t.ForceMeshUpdate();
            var level=new Level{songName=title,levelID="special"};var cell=new Cell{_songNameText=t};
            t.text=raw;Bind("After",cell,level);t.ForceMeshUpdate();
            int before=t.textInfo.characterCount;
            bool artificialEntry=before>0;
            if(artificialEntry)t.textInfo.characterCount=0;
            pluginType.GetMethod("Generated",Flags).Invoke(plugin,new object[]{t});
            pluginType.GetMethod("OnCanvas",Flags).Invoke(plugin,null);
            var b=Bounds(t);
            var actualText=t.text;
            m=new object[]{t,actualText,0};
            bool finalMapped=(bool)check.Invoke(null,m);
            Debug.Log("SPECIAL_ROW naturalZero="+(!artificialEntry)+" chars="+t.textInfo.characterCount+" width="+b.Item1+" height="+b.Item2+" mapped="+finalMapped+" replacements="+m[2]);
            Need(t.textInfo.characterCount>0&&t.textInfo.meshInfo.Any(x=>x.vertexCount>0),"special actual glyph meshes visible");
            Need(finalMapped,"special glyph source verified after fit");
            Need(b.Item1<=37.721f&&b.Item2<=5.741f,"special fitted extents");
            // Existing same binding must not run another full recovery after the
            // game resets long text; successful effective text stays in place.
            var effective=t.text;var size=t.fontSize;
            t.text=raw;Bind("Before",cell,level);Bind("After",cell,level);
            Need(t.text==effective&&Math.Abs(t.fontSize-size)<1e-5f,"same binding reuse retains repaired display without repeated fit");
            Bind("Before",cell,new Level{songName="Other",levelID="different"});
            Need(t.overflowMode==TextOverflowModes.Ellipsis&&Math.Abs(t.fontSize-4)<1e-5f,"special reuse restores settings");
        }
        finally{UnityEngine.Object.DestroyImmediate(canvas);}
    }
    public static void Run()
    {
        try
        {
            Debug.Log("ROW_PROBE_ACTUAL_TMP "+typeof(TMP_FontAsset).Assembly.Location);
            var cmd=Environment.GetCommandLineArgs();
            string ipa=cmd.SkipWhile(x=>x!="-rowIPA").Skip(1).First();
            string fix=cmd.SkipWhile(x=>x!="-rowFix").Skip(1).First();
            Assembly.Load(File.ReadAllBytes(ipa));
            pluginType=Assembly.Load(File.ReadAllBytes(fix)).GetType("SongRowFix.Plugin",true);
            plugin=Activator.CreateInstance(pluginType,new object[]{null});
            var settings=ScriptableObject.CreateInstance<TMP_Settings>();
            Set(typeof(TMP_Settings),null,"s_Instance",settings);
            var main=Make("Teko synthetic","Arial");
            var fallback=Make("CJK synthetic","MS Gothic");
            var sample="\u65e5\u672c\u8a9e\u533b\u751f";
            foreach(char c in sample)Need(Pack(fallback,c),"fallback glyph U+"+((int)c).ToString("X"));
            foreach(char c in "Previous English row Dr Marrio ?ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz<>()0123456789/\u2026\u25a1+")Pack(main,c);
            // Use known BMP glyphs and real legacy TMP fallback geometry. This is an
            // artificial font fixture, not a dump of the user's game assets.
            main.fallbackFontAssetTable=new List<TMP_FontAsset>{fallback};
            Set(typeof(TMP_Settings),settings,"m_defaultFontAsset",main);
            Set(typeof(TMP_Settings),settings,"m_fallbackFontAssets",new List<TMP_FontAsset>{fallback});
            Set(typeof(TMP_Settings),settings,"m_defaultFontSize",36f);
            Set(typeof(TMP_Settings),settings,"m_defaultAutoSizeMinRatio",0.5f);
            Set(typeof(TMP_Settings),settings,"m_defaultAutoSizeMaxRatio",2f);
            Set(typeof(TMP_Settings),settings,"m_leadingCharacters",new TextAsset("\u3001\u3002"));
            Set(typeof(TMP_Settings),settings,"m_followingCharacters",new TextAsset("\u300c\u300d"));
            string shortTitle="\u65e5\u672c\u8a9e\u533b\u751f-Dr Marrio";
            string longTitle=string.Concat(Enumerable.Repeat("\u65e5\u672c\u8a9e",8))+" Dr Marrio";
            Verify(main,fallback,"Normal Latin row",1,5.74f,0);
            Verify(main,fallback,shortTitle,1,5.74f,1);
            Verify(main,fallback,shortTitle,1.8f,5.74f,2);
            Verify(main,fallback,shortTitle,3,5.74f,3);
            Verify(main,fallback,longTitle,1.8f,5.74f,4);
            Verify(main,fallback,longTitle,3,5.74f,5);
            VerifySpecial(main,fallback);
            Need(failures>0,"actual Ellipsis zero-character reproduction in synthetic fixture");
            Need(repairs==failures,"all actual TMP zero-character failures recovered");
            Debug.Log("ROW_PROBE_PASS assertions="+assertions+" zero="+failures+" repaired="+repairs+" healthy="+healthy+" shortened="+shortens);
            EditorApplication.Exit(0);
        }
        catch(Exception e){Debug.LogError("ROW_PROBE_FAIL "+e);EditorApplication.Exit(1);}
    }
}
