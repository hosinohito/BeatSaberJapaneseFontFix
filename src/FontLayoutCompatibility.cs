using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using UnityEngine;

namespace BeatSaberJapaneseFontFix
{
    // TextMeshPro uses the face ascender/descender multiplied by its glyph
    // drawing scale to compute line bounds. Changing the drawing scale must
    // not also change the layout box. Keep the two calculations explicit.
    internal static class VerticalLayout
    {
        internal static bool Finite(float x) => !float.IsNaN(x) && !float.IsInfinity(x);
        internal static bool Positive(float x) => Finite(x) && x > 0f;
        internal static float Remap(float value, float sourcePoint, float sourceScale,
            float destinationPoint, float destinationScale)
            => value * (sourceScale / sourcePoint) * (destinationPoint / destinationScale);

        // Both 2.1.6 and Unity 6's mesh generation use FaceInfo.baseline
        // multiplied by the per-face scale twice (not character.scale).
        internal static float RemapBaseline(float value, float sourcePoint, float sourceScale,
            float destinationPoint, float destinationScale)
            => Remap(value, sourcePoint, sourceScale, destinationPoint, destinationScale)
               * (sourceScale / destinationScale);
    }

    internal sealed class FaceLayout
    {
        private const BindingFlags Instance = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        private readonly PropertyInfo info, point, scale, baseline;
        private readonly PropertyInfo[] vertical, richText;
        private static PropertyInfo Prop(Type t, string name) => t.GetProperty(name, Instance)
            ?? throw new MissingMemberException(t.FullName, name);
        internal FaceLayout(Type font)
        {
            info = Prop(font, "faceInfo");
            var t = info.PropertyType;
            point = Prop(t, "pointSize");
            scale = Prop(t, "scale");
            baseline = Prop(t, "baseline");
            vertical = new[] { Prop(t, "ascentLine"), Prop(t, "descentLine"),
                Prop(t, "lineHeight"), Prop(t, "capLine"), Prop(t, "meanLine") };
            richText = new[] { Prop(t, "superscriptOffset"), Prop(t, "subscriptOffset"),
                Prop(t, "superscriptSize"), Prop(t, "subscriptSize") };
            if (info.GetSetMethod(true) == null) throw new MissingMethodException("faceInfo setter");
        }
        private static float Get(PropertyInfo p, object v) => Convert.ToSingle(p.GetValue(v, null));
        private static void Put(PropertyInfo p, object v, float value) => p.SetValue(v, value, null);
        private bool Valid(object f)
        {
            return VerticalLayout.Positive(Get(point, f)) && VerticalLayout.Positive(Get(scale, f))
                && VerticalLayout.Finite(Get(baseline, f)) && VerticalLayout.Positive(Get(vertical[2], f))
                && Get(vertical[0], f) > Get(vertical[1], f)
                && Array.TrueForAll(vertical, p => VerticalLayout.Finite(Get(p, f)));
        }

        // Reference is a real, unmodified Japanese fallback of the game.
        // Only the mod's own asset is written. Geometry/atlas/style/pointSize
        // remain the Yu Gothic original. Compare in em/scale rather than
        // copying raw pixels from assets baked at a different resolution.
        internal bool MatchPreferred(object destination, object reference, float targetScale, out float glyphMultiplier)
        {
            glyphMultiplier = 1;
            var src = info.GetValue(reference, null)!;
            var dst = info.GetValue(destination, null)!;
            if (!Valid(src) || !Valid(dst) || !VerticalLayout.Positive(targetScale)) return false;
            float p0 = Get(point, src), s0 = Get(scale, src), p1 = Get(point, dst);
            // Keep face scale / point size equal to the original fallback;
            // TMP percentage line-height and sub/sup tags use that ratio
            // without character.scale. The owned character gets a compensating
            // multiplier so the actual drawn Yu Gothic glyph still has 0.8.
            float layoutFaceScale = s0 / p0 * p1;
            if (!VerticalLayout.Positive(layoutFaceScale)) return false;
            float multiplier = targetScale / layoutFaceScale;
            if (!VerticalLayout.Positive(multiplier)) return false;
            foreach (var p in vertical)
            {
                float value = VerticalLayout.Remap(Get(p, src), p0, s0, p1, targetScale);
                if (!VerticalLayout.Finite(value)) return false;
                Put(p, dst, value);
            }
            float b = VerticalLayout.RemapBaseline(Get(baseline, src), p0, s0, p1, layoutFaceScale);
            if (!VerticalLayout.Finite(b)) return false;
            Put(baseline, dst, b);
            // Tag offsets/sizes use face scale / point size (not glyph scale).
            // Since the ratio now matches the reference, copy the original
            // tag offsets and dimensionless sizes rather than raw Yu settings.
            foreach (var p in richText)
            {
                float value = Get(p, src);
                if (!VerticalLayout.Finite(value)) return false;
                Put(p, dst, value);
            }
            Put(scale, dst, layoutFaceScale);
            if (!Valid(dst)) return false;
            info.GetSetMethod(true)!.Invoke(destination, new[] { dst });
            glyphMultiplier = multiplier;
            return true;
        }
        internal bool CompensateFallback(object destination, object reference, float glyphRatio)
        {
            var src = info.GetValue(reference, null)!;
            var dst = info.GetValue(destination, null)!;
            if (!Valid(src) || !Valid(dst) || !VerticalLayout.Positive(glyphRatio)) return false;
            if (Get(point, src) != Get(point, dst) || Get(scale, src) != Get(scale, dst)) return false;
            foreach (var p in vertical)
            {
                float value = Get(p, src) / glyphRatio;
                if (!VerticalLayout.Finite(value)) return false;
                Put(p, dst, value);
            }
            // The face scale is unchanged here; the baseline offset calculation
            // does not use character.scale. The original baseline is retained.
            Put(baseline, dst, Get(baseline, src));
            if (!Valid(dst)) return false;
            info.GetSetMethod(true)!.Invoke(destination, new[] { dst });
            return true;
        }
        internal float Scale(object font) => Get(scale, info.GetValue(font, null)!);
    }

    // A private display view for a legacy CJK fallback that would otherwise
    // shrink its line bounds. The shared original font, glyph, material and
    // atlas remain untouched. No private view enters a fallback list.
    internal sealed class LegacyLayoutViews : IDisposable
    {
        private sealed class IdentityComparer : IEqualityComparer<object>
        {
            internal static readonly IdentityComparer Instance = new IdentityComparer();
            public new bool Equals(object? x, object? y) => ReferenceEquals(x, y);
            public int GetHashCode(object obj) => RuntimeHelpers.GetHashCode(obj);
        }
        private sealed class View
        {
            internal readonly UnityEngine.Object Font;
            internal readonly Dictionary<object, object> Characters = new Dictionary<object, object>(IdentityComparer.Instance);
            internal View(UnityEngine.Object font) { Font = font; }
        }
        private const BindingFlags Instance = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        private readonly FaceLayout faces;
        private readonly PropertyInfo characterScale, glyphIndex; private readonly PropertyInfo? characterOwner;
        private readonly MemberInfo material;
        private readonly PropertyInfo atlases, glyphLookup, populationMode; private readonly PropertyInfo? instanceId;
        private static MemberInfo Member(Type t,string name) =>
            (MemberInfo?)t.GetProperty(name, Instance) ?? t.GetField(name, Instance)
            ?? throw new MissingMemberException(t.FullName,name);
        private static object? ReadMember(MemberInfo m,object instance) =>
            m is PropertyInfo p ? p.GetValue(instance,null) : ((FieldInfo)m).GetValue(instance);
        private static bool SameUnityResource(object? a, object? b) => ReferenceEquals(a,b)
            || (a is UnityEngine.Object u && b is UnityEngine.Object v && u!=null && v!=null && u==v);
        private readonly MethodInfo shallowCopy = typeof(object).GetMethod("MemberwiseClone", Instance)!;
        private readonly Dictionary<object, View> current = new Dictionary<object, View>(IdentityComparer.Instance);
        private readonly HashSet<object> ownedFonts = new HashSet<object>(IdentityComparer.Instance);
        internal LegacyLayoutViews(Type fontType, Type characterType, FaceLayout faces, bool requiresCharacterOwner=false)
        {
            // Unity 6's TMP_FontAsset.OnDestroy explicitly destroys its atlas
            // textures and material. A shared-resource view cannot safely be
            // owned there. Refuse any runtime with an asset destroy callback
            // until a separately validated ownership-safe variant exists.
            for(Type? t=fontType;t!=null&&t!=typeof(UnityEngine.Object);t=t.BaseType)
                if(t.GetMethod("OnDestroy",Instance|BindingFlags.DeclaredOnly,null,Type.EmptyTypes,null)!=null)
                    throw new NotSupportedException("TMP font destroys owned rendering resources");
            this.faces = faces;
            characterScale = characterType.GetProperty("scale", Instance) ?? throw new MissingMemberException("TMP character scale");
            // The actual 1.29.1 game uses a separate out fontAsset and
            // TMP_Character has no textAsset. Newer owner-based resolvers
            // require the property on the replacement character.
            characterOwner = characterType.GetProperty("textAsset", Instance);
            if (requiresCharacterOwner && characterOwner?.GetSetMethod(true) == null)
                throw new MissingMethodException("TMP character owner setter");
            glyphIndex = characterType.GetProperty("glyphIndex", Instance) ?? throw new MissingMemberException("TMP character glyphIndex");
            material = Member(fontType,"material");
            atlases = fontType.GetProperty("atlasTextures", Instance) ?? throw new MissingMemberException("TMP font atlasTextures");
            glyphLookup = fontType.GetProperty("glyphLookupTable", Instance) ?? throw new MissingMemberException("TMP font glyphLookupTable");
            populationMode = fontType.GetProperty("atlasPopulationMode", Instance) ?? throw new MissingMemberException("TMP font atlasPopulationMode");
            instanceId = fontType.GetProperty("instanceID", Instance);
            if(populationMode.GetSetMethod(true)==null||!populationMode.PropertyType.IsEnum||
                !Enum.IsDefined(populationMode.PropertyType,"Static"))
                throw new MissingMemberException("TMP static atlas mode");
        }
        internal bool Owns(object font) => ownedFonts.Contains(font);
        private bool SameAtlases(object original, object clone)
        {
            if (!SameUnityResource(ReadMember(material,original),ReadMember(material,clone))) return false;
            if (!(atlases.GetValue(original, null) is Array a) || !(atlases.GetValue(clone, null) is Array b) || a.Length != b.Length) return false;
            for (int i = 0; i < a.Length; i++) if (!SameUnityResource(a.GetValue(i),b.GetValue(i))) return false;
            return true;
        }
        private bool HasGlyph(object font, object character)
            => glyphLookup.GetValue(font, null) is IDictionary d && d.Contains(glyphIndex.GetValue(character, null)!);
        internal bool TryResolve(object original, object character, float targetScale,
            out object? replacementFont, out object? replacementCharacter)
        {
            replacementFont = replacementCharacter = null;
            if (!(original is UnityEngine.Object unityFont) || unityFont == null || Owns(original)) return false;
            float sourceScale = faces.Scale(original);
            float originalCharScale = Convert.ToSingle(characterScale.GetValue(character, null));
            if (!VerticalLayout.Positive(sourceScale) || !VerticalLayout.Positive(originalCharScale)
                || !VerticalLayout.Positive(targetScale)) return false;
            float ratio = targetScale / sourceScale;
            if (Math.Abs(ratio - 1f) <= 0.00001f) return false;
            float desired = originalCharScale * ratio;
            if (!VerticalLayout.Positive(desired)) return false;

            if (!current.TryGetValue(original, out var view) || view.Font == null
                || !SameAtlases(original, view.Font) || !HasGlyph(view.Font, character))
            {
                // A dynamic asset can append a new atlas/glyph. Its old view may
                // be held by a TMP lookup cache, so do not destroy it early.
                // Limit snapshots rather than consuming unbounded memory.
                if (ownedFonts.Count >= 24) return false;
                UnityEngine.Object? clone = null;
                try
                {
                    object modeBefore=populationMode.GetValue(original,null)!;
                    clone = UnityEngine.Object.Instantiate(unityFont);
                    if (clone == null) return false;
                    clone.name = "BeatSaberJapaneseFontFix - Legacy " + unityFont.name + " " + clone.GetInstanceID();
                    clone.hideFlags = HideFlags.DontSave;
                    // Do not allow the snapshot to pack or modify a shared
                    // dynamic atlas, even if another lookup uses the view.
                    object staticMode=Enum.Parse(populationMode.PropertyType,"Static");
                    populationMode.GetSetMethod(true)!.Invoke(clone,new[]{staticMode});
                    if(!Equals(populationMode.GetValue(clone,null),staticMode)||
                        !Equals(populationMode.GetValue(original,null),modeBefore)||
                        unityFont.GetInstanceID()==clone.GetInstanceID()||
                        (instanceId!=null&&Equals(instanceId.GetValue(original,null),instanceId.GetValue(clone,null)))||
                        !SameAtlases(original,clone)||!HasGlyph(clone,character)||
                        !faces.CompensateFallback(clone,original,ratio)) return false;
                    view = new View(clone);
                    current[original] = view;
                    ownedFonts.Add(clone);
                    clone = null;
                }
                finally { if (clone != null) UnityEngine.Object.Destroy(clone); }
            }
            if (!faces.CompensateFallback(view.Font, original, ratio)) return false;
            if (!view.Characters.TryGetValue(character, out var c))
            {
                // Copy the TMP_Character object only. Its actual atlas glyph is
                // shared read-only. Neither its scale nor owner is changed.
                c = shallowCopy.Invoke(character, null)!;
                if(characterOwner?.GetSetMethod(true)!=null)
                {
                    characterOwner.GetSetMethod(true)!.Invoke(c, new object[] { view.Font });
                    if (!ReferenceEquals(characterOwner.GetValue(c, null), view.Font)) return false;
                }
                view.Characters.Add(character, c);
            }
            characterScale.SetValue(c, desired, null);
            replacementFont = view.Font;
            replacementCharacter = c;
            return true;
        }
        public void Dispose()
        {
            foreach (var f in ownedFonts)
                if (f is UnityEngine.Object u && u != null) UnityEngine.Object.Destroy(u);
            ownedFonts.Clear();
            current.Clear();
        }
    }
}