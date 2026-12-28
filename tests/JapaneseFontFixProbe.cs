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

    private static TMP_FontAsset Make(string name, string family)
    {
        // Prefer explicit Windows font family; the probe's fonts are synthetic fixtures.
        string file = Font.GetPathsToOSFonts().FirstOrDefault(x => Path.GetFileName(x).Equals(family == "Arial" ? "arial.ttf" : "msgothic.ttc", StringComparison.OrdinalIgnoreCase));
Font source = !string.IsNullOrEmpty(file) ? new Font(file) : Font.CreateDynamicFontFromOSFont(family, 52);
Debug.Log("FIXTURE_SOURCE " + family + " file=" + (file == null ? "none" : Path.GetFileName(file)) + " name=" + source.name);
        TMP_FontAsset a = TMP_FontAsset.CreateFontAsset(source, 52, 6, GlyphRenderMode.SDFAA, 1024, 1024, AtlasPopulationMode.Dynamic);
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
            TMP_FontAsset primary = Make("Teko-Test", "Arial");
            TMP_FontAsset legacy = Make("NotoSansKR-Medium SDF", "MS Gothic");
            Need(Pack(primary, (uint)'A', (uint)'?'), "native primary ASCII fixture");
            Need(Pack(legacy, 0x65e5), "legacy Japanese fixture");
            primary.fallbackFontAssetTable = new List<TMP_FontAsset> { legacy };

            SetField(typeof(TMP_Settings), settings, "m_defaultFontAsset", primary);
            SetField(typeof(TMP_Settings), settings, "m_fallbackFontAssets", new List<TMP_FontAsset> { legacy });
            SetField(typeof(TMP_Settings), settings, "m_defaultFontSize", 36f);
            SetField(typeof(TMP_Settings), settings, "m_defaultAutoSizeMinRatio", 0.5f);
            SetField(typeof(TMP_Settings), settings, "m_defaultAutoSizeMaxRatio", 2f);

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
            Need(Math.Abs(preferredFont.faceInfo.scale - 0.8f) < 1e-5f, "preferred Yu Gothic target scale");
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
                if (!Pack(preferredFont, cp))
                {
                    missing = cp; break;
                }
            }
            Need(missing != 0, "uncovered Han codepoint available for fallback test");
            bool realFallback = Pack(legacy, missing);
            if (!realFallback)
            {
                var fallback = new TMP_Character(missing, legacy.characterLookupTable[0x65e5].glyph);
                fallback.scale = 1f;
                legacy.characterLookupTable.Add(missing, fallback);
                legacy.characterTable.Add(fallback);
            }
            result = Resolve(missing, primary, out selected);
            Need(result != null && selected == legacy, "missing Yu character uses original fallback route: U+" + missing.ToString("X") + " actualGlyph=" + realFallback);
            Need(Math.Abs(result.scale * selected.faceInfo.scale - 0.8f) < 1e-5f, "fallback glyph effective scale 0.8");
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
                "OS font unavailable mode still normalizes prior fallback");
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
