using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using TMPro;
using UnityEngine;
using UnityEngine.TextCore.LowLevel;

namespace BeatSaberJapaneseFontFix
{
    internal sealed class ReferenceIdentity<T> : IEqualityComparer<T> where T : class
    {
        public static readonly ReferenceIdentity<T> Instance = new ReferenceIdentity<T>();
        public bool Equals(T? a, T? b) => ReferenceEquals(a, b);
        public int GetHashCode(T value) => RuntimeHelpers.GetHashCode(value);
    }

    internal static class JapaneseCodepoints
    {
        public static bool Includes(uint u) =>
            (u >= 0x3040 && u <= 0x30ff) || (u >= 0x31f0 && u <= 0x31ff) ||
            (u >= 0xff66 && u <= 0xff9f) || (u >= 0x1b000 && u <= 0x1b16f) ||
            (u >= 0x3400 && u <= 0x4dbf) || (u >= 0x4e00 && u <= 0x9fff) ||
            (u >= 0xf900 && u <= 0xfaff) || (u >= 0x20000 && u <= 0x2ee5f) ||
            (u >= 0x2f800 && u <= 0x2fa1f) || (u >= 0x30000 && u <= 0x323af) ||
            u == 0x3001 || u == 0x3002 || (u >= 0x3005 && u <= 0x3007) || u == 0x301c;

        public static bool Includes(string? s)
        {
            if (string.IsNullOrEmpty(s)) return false;
            for (int i = 0; i < s!.Length; i++)
            {
                uint u = s[i];
                if (char.IsHighSurrogate(s[i]) && i + 1 < s.Length && char.IsLowSurrogate(s[i + 1]))
                    u = (uint)char.ConvertToUtf32(s[i], s[++i]);
                if (Includes(u)) return true;
            }
            return false;
        }
    }

    internal sealed class FontFixCore : IDisposable
    {
        internal const float TargetScale = 0.8f;
        private const string HarmonyId = "jp.hoshinohito.BeatSaberJapaneseFontFix";
        private static FontFixCore? active;
        private readonly Action<string> log;
        private readonly Dictionary<TMP_Character, Normalized> normalized =
            new Dictionary<TMP_Character, Normalized>(ReferenceIdentity<TMP_Character>.Instance);
        private readonly HashSet<TMP_FontAsset> sharedFallbacks =
            new HashSet<TMP_FontAsset>(ReferenceIdentity<TMP_FontAsset>.Instance);
        private readonly HashSet<uint> unavailable = new HashSet<uint>();
        private TMP_FontAsset? ownedAsset;
        private Font? sourceOwned;
        private Harmony? patcher;
        private MethodBase? resolver;
        private bool installed, disposed, patchReady, warnedLookup, warnedUnavailable;
        private int fontAttempts;
        private readonly bool tryYu;
        internal TMP_FontAsset? PreferredFont => ownedAsset;
        internal bool PatchReady => patchReady;

        private sealed class Normalized
        {
            public readonly TMP_FontAsset Font;
            public readonly float Original;
            public float Applied;
            public Normalized(TMP_FontAsset font, float original, float applied)
            { Font = font; Original = original; Applied = applied; }
        }

        internal FontFixCore(Action<string> log, bool tryYu = true)
        { this.log = log; this.tryYu = tryYu; }

        internal void Install()
        {
            if (installed || disposed) return;
            if (active != null) throw new InvalidOperationException("A font fix is already active.");
            installed = true;
            active = this;
            try
            {
                Type t = typeof(TMP_FontAsset).Assembly.GetType("TMPro.TMP_FontAssetUtilities", true)!;
                resolver = t.GetMethod("GetCharacterFromFontAsset_Internal",
                    BindingFlags.Static | BindingFlags.NonPublic, null,
                    new[] { typeof(uint), typeof(TMP_FontAsset), typeof(bool), typeof(FontStyles), typeof(FontWeight), typeof(bool).MakeByRefType(), typeof(TMP_FontAsset).MakeByRefType() },
                    null);
                if (resolver == null || ((MethodInfo)resolver).ReturnType != typeof(TMP_Character))
                    throw new MissingMethodException("Expected TMP glyph resolver with out fontAsset was not found.");
                patcher = new Harmony(HarmonyId);
                MethodInfo before = typeof(FontFixCore).GetMethod(nameof(Before), BindingFlags.Static | BindingFlags.NonPublic)!;
                MethodInfo after = typeof(FontFixCore).GetMethod(nameof(After), BindingFlags.Static | BindingFlags.NonPublic)!;
                patcher.Patch(resolver, prefix: new HarmonyMethod(before), postfix: new HarmonyMethod(after));
                patchReady = true;
                log("Japanese glyph resolver installed.");
            }
            catch (Exception e)
            {
                try { patcher?.UnpatchSelf(); } catch { }
                patcher = null; patchReady = false;
                log("Glyph resolver not compatible; existing CJK size correction only: " + e.GetType().Name);
            }
        }

        internal static bool IsTeko(TMP_FontAsset font)
        {
            if (font == null) return false;
            return string.Equals(font.faceInfo.familyName, "Teko", StringComparison.OrdinalIgnoreCase) ||
                   (font.name ?? "").StartsWith("Teko-", StringComparison.OrdinalIgnoreCase);
        }

        internal static bool IsKnownCjk(TMP_FontAsset font)
        {
            if (font == null) return false;
            var n = font.name ?? "";
            var family = font.faceInfo.familyName ?? "";
            return n.StartsWith("NotoSansJP-", StringComparison.OrdinalIgnoreCase) ||
                   n.StartsWith("NotoSansKR-", StringComparison.OrdinalIgnoreCase) ||
                   n.StartsWith("SourceHanSansCN-", StringComparison.OrdinalIgnoreCase) ||
                   family.Equals("Noto Sans JP", StringComparison.OrdinalIgnoreCase) ||
                   family.Equals("Noto Sans KR", StringComparison.OrdinalIgnoreCase) ||
                   family.Equals("Source Han Sans CN", StringComparison.OrdinalIgnoreCase);
        }

        private bool IsEstablished(TMP_FontAsset font) =>
            font != null && (IsTeko(font) || IsKnownCjk(font) || sharedFallbacks.Contains(font));

        private bool IsLegacy(TMP_FontAsset font) =>
            font != null && !ReferenceEquals(font, ownedAsset) && !IsTeko(font) &&
            (IsKnownCjk(font) || sharedFallbacks.Contains(font));

        // A prefix only on the verified 1.29.1 resolver. It leaves the original
        // search graph untouched; non-CJK/native-primary/missing glyphs all go
        // through the original method with the same arguments as before.
        private static bool Before(uint unicode, TMP_FontAsset sourceFontAsset,
            bool includeFallbacks, ref bool isAlternativeTypeface, ref TMP_FontAsset fontAsset,
            ref TMP_Character __result)
        {
            var self = active;
            if (self == null || self.disposed || !self.patchReady || !includeFallbacks ||
                !JapaneseCodepoints.Includes(unicode) || self.ownedAsset == null || sourceFontAsset == null)
                return true;
            try
            {
                if (!self.IsEstablished(sourceFontAsset) || ReferenceEquals(sourceFontAsset, self.ownedAsset))
                    return true;
                if (IsTeko(sourceFontAsset) && sourceFontAsset.characterLookupTable.ContainsKey(unicode))
                    return true;
                TMP_Character? c = self.TryPreferred(unicode);
                if (c == null) return true;
                __result = c;
                fontAsset = self.ownedAsset!;
                isAlternativeTypeface = false;
                return false;
            }
            catch (Exception e)
            {
                self.WarnLookup(e);
                return true;
            }
        }

        private static void After(uint unicode, ref TMP_FontAsset fontAsset, TMP_Character __result)
        {
            var self = active;
            if (self == null || self.disposed || __result == null || !JapaneseCodepoints.Includes(unicode))
                return;
            try
            {
                if (self.IsLegacy(fontAsset)) self.Normalize(fontAsset, __result);
            }
            catch (Exception e) { self.WarnLookup(e); }
        }

        private void WarnLookup(Exception e)
        {
            if (!warnedLookup)
            {
                warnedLookup = true;
                log("Japanese lookup returned to prior font: " + e.GetType().Name);
            }
        }

        private static readonly MethodInfo? AddOne = typeof(TMP_FontAsset).GetMethod("TryAddCharacterInternal",
            BindingFlags.Instance | BindingFlags.NonPublic, null,
            new[] { typeof(uint), typeof(TMP_Character).MakeByRefType() }, null);

        private static bool TryPack(TMP_FontAsset asset, uint unicode)
        {
            if (asset.characterLookupTable.ContainsKey(unicode)) return true;
            if (AddOne == null) return false;
            // Use the actual game's one-glyph packing path. The old batch
            // path can return unpopulated entries even when a face has loaded.
            object?[] args = { unicode, null };
            return AddOne.Invoke(asset, args) is bool added && added && args[1] is TMP_Character;
        }
        private TMP_Character? TryPreferred(uint unicode)
        {
            var a = ownedAsset;
            if (a == null || unavailable.Contains(unicode)) return null;
            if (a.characterLookupTable.TryGetValue(unicode, out var c)) return c;
            // Public TMP API also resolves dynamically into the atlas. Missing
            // characters or an exhausted atlas remain the game's old fallback.
            if (!TryPack(a, unicode) || !a.characterLookupTable.TryGetValue(unicode, out c))
            {
                unavailable.Add(unicode);
                return null;
            }
            return c;
        }

        private bool Normalize(TMP_FontAsset font, TMP_Character c)
        {
            if (!JapaneseCodepoints.Includes(c.unicode)) return false;
            float face = font.faceInfo.scale;
            if (face <= 0f || float.IsNaN(face) || float.IsInfinity(face)) return false;
            if (normalized.TryGetValue(c, out var old))
            {
                // Do not overwrite another mod's subsequent character changes.
                if (!ReferenceEquals(old.Font, font) || Math.Abs(c.scale - old.Applied) > 0.00001f)
                    return false;
                float next = old.Original * TargetScale / face;
                if (Math.Abs(next - old.Applied) <= 0.00001f) return false;
                c.scale = next; old.Applied = next;
                return true;
            }
            float original = c.scale;
            if (original <= 0f || float.IsNaN(original) || float.IsInfinity(original)) return false;
            float target = original * TargetScale / face;
            if (Math.Abs(target - original) <= 0.00001f) return false;
            normalized.Add(c, new Normalized(font, original, target));
            c.scale = target;
            return true;
        }

        internal int Refresh()
        {
            if (!installed || disposed) return 0;
            try
            {
                var fs = TMP_Settings.fallbackFontAssets;
                if (fs != null) foreach (var a in fs)
                    if (a != null && !IsTeko(a) && !ReferenceEquals(a, ownedAsset)) sharedFallbacks.Add(a);
            }
            catch { /* TMP Settings can be absent very early in boot. */ }

            bool newFont = false;
            if (tryYu && patchReady && ownedAsset == null && fontAttempts < 6)
            {
                fontAttempts++;
                newFont = TryCreatePreferred();
                if (!newFont && fontAttempts == 6 && !warnedUnavailable)
                {
                    warnedUnavailable = true;
                    log("Yu Gothic is unavailable; using the original CJK fallbacks.");
                }
            }
            int changed = 0;
            foreach (var a in Resources.FindObjectsOfTypeAll<TMP_FontAsset>())
            {
                if (!IsLegacy(a)) continue;
                var chars = a.characterTable;
                if (chars == null) continue;
                foreach (var c in chars)
                    if (c != null && Normalize(a, c)) changed++;
            }
            // Clear abandoned Unity assets after menu changes; no per-frame scan.
            foreach (var dead in normalized.Where(p => p.Value.Font == null).Select(p => p.Key).ToArray())
                normalized.Remove(dead);
            sharedFallbacks.RemoveWhere(a => a == null);
            if (newFont || changed > 0)
            {
                foreach (var t in Resources.FindObjectsOfTypeAll<TMP_Text>())
                {
                    if (t == null || !t.isActiveAndEnabled || !JapaneseCodepoints.Includes(t.text)) continue;
                    t.SetAllDirty();
                }
                log("CJK fallback glyphs normalized: " + changed);
            }
            return changed;
        }

        private static readonly string[] Candidates =
        {
            "Yu Gothic UI", "Yu Gothic", "游ゴシック UI", "游ゴシック",
            "Yu Gothic UI Regular", "Yu Gothic Medium"
        };

        internal static bool IsYuName(string? name)
        {
            if (string.IsNullOrEmpty(name)) return false;
            return name!.StartsWith("Yu Gothic", StringComparison.OrdinalIgnoreCase) ||
                   name.StartsWith("游ゴシック", StringComparison.OrdinalIgnoreCase);
        }

        private bool TryCreatePreferred()
        {
            // OS family names are checked before creation to avoid Unity's
            // silently substituted default font. Validate the resulting face.
            string[] osNames;
            try { osNames = Font.GetOSInstalledFontNames(); } catch { osNames = Array.Empty<string>(); }
            foreach (var requested in Candidates)
            {
                string? actual = osNames.FirstOrDefault(n => n.Equals(requested, StringComparison.OrdinalIgnoreCase));
                if (actual == null) continue;
                Font? f = null;
                try
                {
                    f = Font.CreateDynamicFontFromOSFont(actual, 52);
                    if (f != null && AcceptFont(f, true)) return true;
                }
                catch { }
                if (f != null) UnityEngine.Object.Destroy(f);
            }
            // Unity 2019's named OS-font object may not expose a source face
            // that TextCore can pack. Unity's own installed-font path API
            // gives the original Windows Yu Gothic file without copying it.
            try
            {
                var paths = Font.GetPathsToOSFonts();
                foreach (var name in new[] { "YuGothM.ttc", "YuGothR.ttc", "YuGothB.ttc", "YuGothL.ttc" })
                {
                    var path = paths.FirstOrDefault(p => System.IO.Path.GetFileName(p).Equals(name, StringComparison.OrdinalIgnoreCase));
                    if (path == null) continue;
                    Font? f = null;
                    try { f = new Font(path); if (f != null && AcceptFont(f, true)) return true; }
                    catch { }
                    if (f != null) UnityEngine.Object.Destroy(f);
                }
            }
            catch { }
            // BSML 1.6.10 knows how to open the Windows font catalog and can
            // supply the native Font object if Unity's OS-font method fails.
            // This is optional; never change or destroy its shared font asset.
            try
            {
                Type? fm = AppDomain.CurrentDomain.GetAssemblies()
                    .Select(a => a.GetType("BeatSaberMarkupLanguage.FontManager", false)).FirstOrDefault(t => t != null);
                if (fm == null) return false;
                MethodInfo? get = fm.GetMethod("TryGetFontByFamily", BindingFlags.Public | BindingFlags.Static,
                    null, new[] { typeof(string), typeof(Font).MakeByRefType(), typeof(string), typeof(bool) }, null);
                if (get == null) return false;
                foreach (var requested in Candidates)
                {
                    object?[] args = { requested, null, "Regular", true };
                    if (get.Invoke(null, args) is bool yes && yes && args[1] is Font f && f != null &&
                        AcceptFont(f, false)) return true;
                }
            }
            catch { }
            return false;
        }

        private bool AcceptFont(Font source, bool ownsSource)
        {
            TMP_FontAsset? created = null;
            try
            {
                // Actual 1.29.1 has the seven-parameter factory and a one-page
                // dynamic atlas. 52px and 4096 Alpha8 give a large on-demand
                // Japanese cache; no glyphs are packed merely to start the game.
                created = TMP_FontAsset.CreateFontAsset(source, 52, 6, GlyphRenderMode.SDFAA, 4096, 4096, AtlasPopulationMode.Dynamic);
                if (created == null || !IsYuName(created.faceInfo.familyName)) return false;
                var face = created.faceInfo;
                face.scale = TargetScale;
                var property = typeof(TMP_FontAsset).GetProperty("faceInfo", BindingFlags.Public | BindingFlags.Instance);
                var setter = property?.GetSetMethod(true);
                if (setter == null) return false;
                setter.Invoke(created, new object[] { face });
                if (Math.Abs(created.faceInfo.scale - TargetScale) > 0.00001f ||
                    !TryPack(created, 0x65e5) || !TryPack(created, 0x3042))
                    return false;
                created.name = "BeatSaberJapaneseFontFix - Yu Gothic";
                created.hideFlags = HideFlags.DontSave;
                ownedAsset = created;
                if (ownsSource) sourceOwned = source;
                unavailable.Clear();
                log("Japanese preferred face: " + created.faceInfo.familyName + " / " + created.faceInfo.styleName +
                    ", scale=" + created.faceInfo.scale);
                created = null;
                return true;
            }
            catch { return false; }
            finally { if (created != null) UnityEngine.Object.Destroy(created); }
        }

        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            try { patcher?.UnpatchSelf(); } catch { }
            patchReady = false;
            if (ReferenceEquals(active, this)) active = null;
            foreach (var item in normalized)
            {
                try
                {
                    if (item.Value.Font != null && Math.Abs(item.Key.scale - item.Value.Applied) <= 0.00001f)
                        item.Key.scale = item.Value.Original;
                }
                catch { }
            }
            normalized.Clear(); sharedFallbacks.Clear(); unavailable.Clear();
            // The owned TMP asset is never installed into any fallback list.
            if (ownedAsset != null) UnityEngine.Object.Destroy(ownedAsset);
            if (sourceOwned != null) UnityEngine.Object.Destroy(sourceOwned);
            ownedAsset = null; sourceOwned = null;
        }
    }
}
