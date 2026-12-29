using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using TMPro;
using UnityEditor;
using UnityEngine;
using UnityEngine.TextCore.LowLevel;

public static class JapaneseFontFixProbe
{
    private static void Need(bool pass, string text) { if (!pass) throw new Exception(text); Debug.Log("PASS " + text); }

    private static TMP_FontAsset Make(string name, string family, int point=52)
    {
        // Prefer explicit Windows font family; the probe's fonts are synthetic fixtures.
        string file = Font.GetPathsToOSFonts().FirstOrDefault(x => Path.GetFileName(x).Equals(family == "Arial" ? "arial.ttf" : "msgothic.ttc", StringComparison.OrdinalIgnoreCase));
Font source = !string.IsNullOrEmpty(file) ? new Font(file) : Font.CreateDynamicFontFromOSFont(family, point);
Debug.Log("FIXTURE_SOURCE " + family + " file=" + (file == null ? "none" : Path.GetFileName(file)) + " name=" + source.name);
        TMP_FontAsset a = TMP_FontAsset.CreateFontAsset(source, point, 6, GlyphRenderMode.SDFAA, 1024, 1024, AtlasPopulationMode.Dynamic);
        if (a == null) throw new Exception("fixture font failed " + family);
        Debug.Log("FIXTURE_FACE " + a.faceInfo.familyName + "/" + a.faceInfo.styleName + " scale=" + a.faceInfo.scale + " point=" + a.faceInfo.pointSize + " tex=" + a.atlasTexture.width + "x" + a.atlasTexture.height); a.name = name;
        return a;
    }

    private static bool Pack(TMP_FontAsset asset, params uint[] codepoints)
    {
        var m = typeof(TMP_FontAsset).GetMethod("TryAddCharacterInternal", BindingFlags.Instance | BindingFlags.NonPublic,
            null, new[] { typeof(uint), typeof(TMP_Character).MakeByRefType() }, null);
        foreach (uint cp in codepoints)
        {
            if (asset.characterLookupTable.ContainsKey(cp)) continue;
            object[] a = { cp, null };
            if (!(bool)m.Invoke(asset, a)) return false;
        }
        return true;
    }
    private static void SetField(Type t, object target, string name, object value)
    {
        FieldInfo f = t.GetField(name, BindingFlags.Static | BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
        if (f == null) throw new Exception("no field " + name);
        f.SetValue(target, value);
    }

    private static TMP_Character Resolve(uint codepoint, TMP_FontAsset primary, out TMP_FontAsset resultFont)
    {
        Type u = typeof(TMP_FontAsset).Assembly.GetType("TMPro.TMP_FontAssetUtilities");
        MethodInfo resolve = u.GetMethod("GetCharacterFromFontAsset", BindingFlags.Public | BindingFlags.Static,
            null, new[] { typeof(uint), typeof(TMP_FontAsset), typeof(bool), typeof(FontStyles), typeof(FontWeight), typeof(bool).MakeByRefType(), typeof(TMP_FontAsset).MakeByRefType() }, null);
        if (resolve == null) throw new Exception("actual resolver signature not found");
        object[] args = { codepoint, primary, true, FontStyles.Normal, FontWeight.Regular, false, null };
        TMP_Character c = (TMP_Character)resolve.Invoke(null, args);
        resultFont = (TMP_FontAsset)args[6];
        return c;
    }

    private sealed class LineSample
    {
        public float[] Baselines;
        public int[] LineBreakAfter;
        public float[][] Bounds;
        public float PreferredHeight;
    }
    private static LineSample MeasureLines(TMP_FontAsset primary, string value, bool ui, float spacing)
    {
        var canvas = new GameObject("FontLayoutCanvas", typeof(RectTransform), typeof(Canvas));
        var go = new GameObject("FontLayoutText", typeof(RectTransform));
        try
        {
            go.transform.SetParent(canvas.transform,false);
            TMP_Text t = ui ? (TMP_Text)go.AddComponent<TextMeshProUGUI>() : go.AddComponent<TextMeshPro>();
            if (t.rectTransform != null) t.rectTransform.sizeDelta = new Vector2(100,100);
            t.font=primary;
            t.fontSize=5f;
            t.enableAutoSizing=false;
            t.enableWordWrapping=true;
            t.alignment=TextAlignmentOptions.Center;
            t.lineSpacing=spacing;
            t.text=value;
            t.ForceMeshUpdate();
            var info=t.textInfo;
            Need(info.lineCount==2, "fixture has two explicit lines " + (ui?"UGUI":"3D") + " " + value);
            var sample=new LineSample { Baselines=new float[info.lineCount], LineBreakAfter=new int[info.lineCount],
                Bounds=new float[info.lineCount][],PreferredHeight=t.preferredHeight };
            for(int i=0;i<info.lineCount;i++)
            {
                var line=info.lineInfo[i];
                sample.Baselines[i]=line.baseline;
                sample.LineBreakAfter[i]=line.lastCharacterIndex;
                float top=float.NegativeInfinity,bottom=float.PositiveInfinity;
                float inkTop=float.NegativeInfinity,inkBottom=float.PositiveInfinity;
                for(int k=line.firstCharacterIndex;k<=line.lastCharacterIndex;k++)
                {
                    var c=info.characterInfo[k];
                    if(!c.isVisible)continue;
                    top=Math.Max(top,c.topRight.y);
                    bottom=Math.Min(bottom,c.bottomLeft.y);
                    // TMP builds SDF quads with padding around the glyph.
                    // A quad overlap is not necessarily an ink overlap.
                    // For these untransformed fixture glyphs use the font's
                    // actual bearing and height, scaled from its baseline.
                    var metrics=c.textElement.glyph.metrics;
                    float y=c.baseLine+metrics.horizontalBearingY*c.scale;
                    inkTop=Math.Max(inkTop,y);
                    inkBottom=Math.Min(inkBottom,y-metrics.height*c.scale);
                }
                Need(!float.IsInfinity(top)&&!float.IsInfinity(bottom), "visible glyph bounds line " + i);
                sample.Bounds[i]=new[]{line.ascender,line.descender,top,bottom,inkTop,inkBottom};
            }
            Debug.Log("MULTILINE "+(ui?"UGUI":"3D")+" text="+value.Replace("\n","\\n")+" spacing="+spacing+
                " baselines="+string.Join("/",sample.Baselines.Select(v=>v.ToString("R")))+
                " bounds="+string.Join("/",sample.Bounds.Select(x=>string.Join(",",x.Select(v=>v.ToString("R")))))+
                " preferredHeight="+sample.PreferredHeight.ToString("R"));
            return sample;
        }
        finally { UnityEngine.Object.DestroyImmediate(canvas); }
    }
    private static void CompareLines(LineSample old, LineSample updated, string label)
    {
        Need(old.LineBreakAfter.SequenceEqual(updated.LineBreakAfter),"original explicit break indices retained "+label);
        float oldDistance=old.Baselines[0]-old.Baselines[1], newDistance=updated.Baselines[0]-updated.Baselines[1];
        Need(oldDistance>0f&&Math.Abs(oldDistance-newDistance)<0.006f,"original baseline distance retained "+label);
        Need(Math.Abs(old.PreferredHeight-updated.PreferredHeight)<0.02f,"preferred text height retained "+label);
        // Keep the old quad diagnostic separately; its padding can overlap
        // despite actual glyph bounds being separated. A prior 90-to-52
        // fixture found a small quad overlap at unchanged baseline.
        float oldQuad=old.Bounds[0][3]-old.Bounds[1][2];
        float newQuad=updated.Bounds[0][3]-updated.Bounds[1][2];
        if(oldQuad>=-0.006f)
            Debug.Log((newQuad>=-0.006f?"QUAD_NONOVERLAP ":"QUAD_PADDING_OVERLAP ")+
                "oldGap="+oldQuad.ToString("R")+" newGap="+newQuad.ToString("R")+" "+label);
        float oldInk=old.Bounds[0][5]-old.Bounds[1][4];
        float newInk=updated.Bounds[0][5]-updated.Bounds[1][4];
        if(oldInk>=-0.0001f)
            Need(newInk>=-0.0001f,"separated glyph-metric ink bounds retained "+label);
        else Debug.Log("ORIGINAL_INK_OVERLAP oldGap="+oldInk.ToString("R")+" newGap="+newInk.ToString("R")+" "+label);
    }

    public static void Run()
    {
        try
        {
            Debug.Log("JP_FONT_PROBE_ACTUAL_TMP " + typeof(TMP_FontAsset).Assembly.Location);
            string dllArg = Environment.GetCommandLineArgs().SkipWhile(s => s != "-jpFontMod").Skip(1).First();
            Assembly mod = Assembly.Load(File.ReadAllBytes(dllArg));
            Type coreType = mod.GetType("BeatSaberJapaneseFontFix.FontFixCore", true);
            var coreCtor = coreType.GetConstructor(BindingFlags.NonPublic | BindingFlags.Instance, null, new[] { typeof(Action<string>), typeof(bool) }, null);
            MethodInfo install = coreType.GetMethod("Install", BindingFlags.NonPublic | BindingFlags.Instance);
            MethodInfo refresh = coreType.GetMethod("Refresh", BindingFlags.NonPublic | BindingFlags.Instance);
            var preferred = coreType.GetProperty("PreferredFont", BindingFlags.NonPublic | BindingFlags.Instance);
            var patchReady = coreType.GetProperty("PatchReady", BindingFlags.NonPublic | BindingFlags.Instance);

            Debug.Log("Yu Gothic OS candidates: " + string.Join("/", Font.GetOSInstalledFontNames().Where(n => n.IndexOf("Yu Gothic", StringComparison.OrdinalIgnoreCase) >= 0)));
            var settings = ScriptableObject.CreateInstance<TMP_Settings>();
            SetField(typeof(TMP_Settings), null, "s_Instance", settings);
            var args=Environment.GetCommandLineArgs();
            int iPoint=Array.IndexOf(args,"-jpFontLayoutPoint");
            int layoutPoint=iPoint>=0 ? int.Parse(args[iPoint+1]) : 52;
            Need(layoutPoint>=32&&layoutPoint<=100,"fixture layout point range");
            TMP_FontAsset primary = Make("Teko-Test", "Arial", layoutPoint==52?52:72);
            TMP_FontAsset legacy = Make("NotoSansJP-Medium SDF", "MS Gothic",layoutPoint);
            TMP_FontAsset rareFallback = Make("NotoSansKR-Medium SDF", "MS Gothic",layoutPoint==52?52:80);
            var face=legacy.faceInfo;face.scale=.8f;
            typeof(TMP_FontAsset).GetProperty("faceInfo").GetSetMethod(true).Invoke(legacy,new object[]{face});
            Need(Pack(primary, (uint)'A', (uint)'?'), "native primary ASCII fixture");
            Need(Pack(legacy, 0x65e5, 0x30b9, 0x30c6, 0x30fc, 0x30b8, 0x5931, 0x6557, 0x672c, 0x8a9e, 0x3042, 0x6295, 0x7a3f, 0x8868, 0x793a), "legacy Japanese fixture");
            Need(Pack(rareFallback, 0x65e5), "uncovered fallback fixture");
            primary.fallbackFontAssetTable = new List<TMP_FontAsset> { legacy, rareFallback };

            SetField(typeof(TMP_Settings), settings, "m_defaultFontAsset", primary);
            SetField(typeof(TMP_Settings), settings, "m_fallbackFontAssets", new List<TMP_FontAsset> { legacy, rareFallback });
            SetField(typeof(TMP_Settings), settings, "m_defaultFontSize", 36f);
            SetField(typeof(TMP_Settings), settings, "m_defaultAutoSizeMinRatio", 0.5f);
            SetField(typeof(TMP_Settings), settings, "m_defaultAutoSizeMaxRatio", 2f);
            // The synthetic TMP_Settings has no imported default assets.
            // Supply ordinary line-break punctuation; the explicit test lines
            // do not need a full language-specific breaking table.
            SetField(typeof(TMP_Settings), settings, "m_leadingCharacters", new TextAsset("、。）」』】"));
            SetField(typeof(TMP_Settings), settings, "m_followingCharacters", new TextAsset("（「『【"));

            // Actual mesh and preferred-height comparison, including both
            // renderers, default/negative spacing, fixed breaks, and tags.
            var texts = new[] { "ステージ\n失敗", "A?日本\n語A?", "日本<line-height=120%>\n失敗</line-height>",
                "<line-height=1.5em>日本\n<sup>あ</sup>語</line-height>", "<line-height=8>ステージ\n失敗</line-height>" };
            var samples=new List<LineSample>();
            foreach(bool ui in new[]{false,true})
                foreach(float spacing in new[]{0f,-10f})
                    foreach(string value in texts)
                        samples.Add(MeasureLines(primary,value,ui,spacing));
            float oldScale = legacy.characterLookupTable[0x65e5].scale;
            float oldFace = legacy.faceInfo.scale;
            Need(oldFace > 0 && oldScale > 0, "legacy font has metrics");

            object core = coreCtor.Invoke(new object[] { new Action<string>(s => Debug.Log("MOD " + s)), true });
            install.Invoke(core, null);
            Need((bool)patchReady.GetValue(core, null), "exact 1.29.1 glyph resolver Harmony patch");
            refresh.Invoke(core, null);

            TMP_FontAsset preferredFont = (TMP_FontAsset)preferred.GetValue(core, null);
            Need(preferredFont != null, "Windows Yu Gothic is available as a dynamic TMP asset");
            Debug.Log("PREFERRED_FACE " + preferredFont.faceInfo.familyName + " / " + preferredFont.faceInfo.styleName +
                " scale=" + preferredFont.faceInfo.scale + " pointSize=" + preferredFont.faceInfo.pointSize);
            var ni=0;
            foreach(bool ui in new[]{false,true})
                foreach(float spacing in new[]{0f,-10f})
                    foreach(string value in texts)
                        CompareLines(samples[ni++],MeasureLines(primary,value,ui,spacing),(ui?"UGUI":"3D")+"/"+spacing+"/"+value);
            Need(Math.Abs(preferredFont.faceInfo.scale*preferredFont.characterLookupTable[0x65e5].scale - 0.8f) < 1e-5f,
                "preferred Yu Gothic effective target scale");
            TMP_FontAsset selected; TMP_Character result;
            foreach (uint cp in new uint[] { 0x65e5, 0x6295, 0x7a3f, 0x8868, 0x793a, 0x3042, 0x30b9 })
            {
                result = Resolve(cp, primary, out selected);
                Need(result != null && selected == preferredFont, "CJK selection U+" + cp.ToString("X"));
            }
            foreach (uint cp in new uint[] { (uint)'A', (uint)'?' })
            {
                result = Resolve(cp, primary, out selected);
                Need(result != null && selected == primary, "Latin/symbol remains primary U+" + cp.ToString("X"));
            }

            // A rare codepoint absent from the chosen Yu font. Inject a known glyph
            // into a synthetic legacy font only if no real legacy glyph is available.
            uint missing = 0;
            foreach (uint cp in new uint[] { 0x20000, 0x20bb7, 0x2a6a5, 0x2b740, 0x2f800, 0x323af })
            {
                if (!Pack(preferredFont, cp) && !Pack(legacy, cp))
                {
                    missing = cp; break;
                }
            }
            Need(missing != 0, "uncovered Han codepoint available for fallback test");
            bool realFallback = Pack(rareFallback, missing);
            if (!realFallback)
            {
                var fallback = new TMP_Character(missing, rareFallback.characterLookupTable[0x65e5].glyph);
                fallback.scale = 1f;
                rareFallback.characterLookupTable.Add(missing, fallback);
                rareFallback.characterTable.Add(fallback);
            }
            var rareOriginal=rareFallback.characterLookupTable[missing];
            var originalRareScale=rareOriginal.scale;
            var originalRareFace=rareFallback.faceInfo;
            result = Resolve(missing, primary, out selected);
            Need(result != null && selected != rareFallback && selected.material == rareFallback.material &&
                selected.atlasTexture == rareFallback.atlasTexture && result.glyph == rareOriginal.glyph,
                "missing Yu character uses original fallback glyph via private display view: U+" + missing.ToString("X") + " actualGlyph=" + realFallback);
            Need(Math.Abs(result.scale * selected.faceInfo.scale - originalRareScale*0.8f) < 1e-5f, "fallback glyph effective scale 0.8");
            Need(Math.Abs(result.scale*selected.faceInfo.scale*selected.faceInfo.ascentLine/selected.faceInfo.pointSize -
                originalRareScale*originalRareFace.scale*originalRareFace.ascentLine/originalRareFace.pointSize)<1e-5f,
                "fallback character scaling retains original ascent");
            Need(rareOriginal.scale==originalRareScale && rareFallback.faceInfo.Equals(originalRareFace),
                "shared fallback original character and face untouched");
            float scaled = result.scale;
            Resolve(missing, primary, out selected); refresh.Invoke(core, null);
            Need(Math.Abs(result.scale - scaled) < 1e-5f, "normalization idempotent after second lookup and refresh");

            // Render an ordinary mixed string with the exact TMP game assembly.
            var go = new GameObject("SyntheticJapaneseMixed");
            try
            {
                var t = go.AddComponent<TextMeshPro>();
                t.font = primary; t.fontSize = 5f;
                t.text = "A?表示投稿あス";
                t.ForceMeshUpdate();
                Need(t.textInfo.characterCount == t.text.Length, "real TMP mixed text generated");
                for (int i = 0; i < t.textInfo.characterCount; i++)
                {
                    TMP_CharacterInfo c = t.textInfo.characterInfo[i];
                    bool native = i < 2;
                    Debug.Log("MIXED char=" + ((uint)c.character).ToString("X") + " font=" + c.fontAsset.name + " point=" + c.pointSize + " scale=" + c.scale);
                    Need(c.fontAsset == (native ? primary : preferredFont), "actual TMP characterInfo font at " + i);
                }
            }
            finally { UnityEngine.Object.DestroyImmediate(go); }

            ((IDisposable)core).Dispose();
            Need(Math.Abs(legacy.characterLookupTable[0x65e5].scale - oldScale) < 1e-5f, "legacy scale restored on unload");
            result = Resolve(0x65e5, primary, out selected);
            Need(selected == legacy, "original resolver restored after unpatch");

            object noYu = coreCtor.Invoke(new object[] { new Action<string>(s => Debug.Log("MOD_NO_YU " + s)), false });
            install.Invoke(noYu, null); refresh.Invoke(noYu, null);
            result = Resolve(0x65e5, primary, out selected);
            Need(result != null && selected == legacy && Math.Abs(result.scale * selected.faceInfo.scale - 0.8f) < 1e-5f,
                "OS font unavailable mode keeps original .8 Japanese fallback");
            ((IDisposable)noYu).Dispose();
            Debug.Log("JP_FONT_PROBE_PASS");
            EditorApplication.Exit(0);
        }
        catch (Exception e)
        {
            Debug.LogException(e);
            Debug.LogError("JP_FONT_PROBE_FAIL");
            EditorApplication.Exit(1);
        }
    }
}
