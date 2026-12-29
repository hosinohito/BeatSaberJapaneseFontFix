using System;
using System.Collections.Generic;

// This CPU-only fixture models the TMP properties and Unity Object identity
// required by FontLayoutCompatibility.cs. Actual TMP mesh tests are separate.
namespace UnityEngine
{
    public enum HideFlags { DontSave }
    public class Object
    {
        public string name = "";
        public HideFlags hideFlags;
        public static T Instantiate<T>(T x) where T : Object => (T)x.MemberwiseClone();
        public static void Destroy(Object x) { }
        public int GetInstanceID() => System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(this);
    }
}

namespace BeatSaberJapaneseFontFix
{
    internal struct FixtureFace
    {
        public int pointSize { get; set; }
        public float scale { get; set; }
        public float ascentLine { get; set; }
        public float descentLine { get; set; }
        public float lineHeight { get; set; }
        public float baseline { get; set; }
        public float capLine { get; set; }
        public float meanLine { get; set; }
        public float superscriptOffset { get; set; }
        public float subscriptOffset { get; set; }
        public float superscriptSize { get; set; }
        public float subscriptSize { get; set; }
    }
    internal enum FixtureAtlasMode { Static, Dynamic }
    internal class FixtureFont : UnityEngine.Object
    {
        public FixtureFace faceInfo { get; set; }
        public object material = new object();
        public int instanceID => GetInstanceID();
        public FixtureAtlasMode atlasPopulationMode { get; set; } = FixtureAtlasMode.Dynamic;
        public object[] atlasTextures { get; } = { new object() };
        public Dictionary<uint, object> glyphLookupTable { get; } = new Dictionary<uint, object>();
    }
    // The actual 1.29.1 TMP contract has neither extra instanceID nor
    // textAsset; the caller receives the owning font through an out argument.
    internal sealed class FixtureOldFont : UnityEngine.Object
    {
        public FixtureFace faceInfo { get; set; }
        public object material = new object();
        public FixtureAtlasMode atlasPopulationMode { get; set; } = FixtureAtlasMode.Dynamic;
        public object[] atlasTextures { get; } = { new object() };
        public Dictionary<uint,object> glyphLookupTable { get; }=new Dictionary<uint,object>();
    }
    internal sealed class FixtureOldCharacter
    {
        public float scale { get; set; }=1;
        public uint glyphIndex { get; set; }
    }
    internal sealed class FixturePropertyFont : FixtureFont
    {
        public new object material { get; } = new object();
    }
    internal sealed class FixtureDestroyingFont : FixtureFont
    {
        private void OnDestroy() { /* Models a newer TMP that owns atlas/material destruction. */ }
    }
    internal sealed class FixtureCharacter
    {
        public object textAsset { get; set; } = new object();
        public float scale { get; set; } = 1;
        public uint glyphIndex { get; set; }
    }
    internal static class FontLayoutCompatibilityProbe
    {
        private static int assertions;
        private static void Need(bool pass, string label)
        {
            if (!pass) throw new Exception(label);
            assertions++;
            Console.WriteLine("PASS " + label);
        }
        private static bool Near(float x, float y) => Math.Abs(x-y) < 1e-5f;
        private static float Asc(FixtureFace f, float c=1) => f.ascentLine / f.pointSize * f.scale * c;
        private static float Desc(FixtureFace f, float c=1) => f.descentLine / f.pointSize * f.scale * c;
        private static float Line(FixtureFace f, float c=1) => f.lineHeight / f.pointSize * f.scale * c;
        private static float Baseline(FixtureFace f) => f.baseline / f.pointSize * f.scale * f.scale;
        private static float Step(float oldDesc, float nextAsc, float gap, float spacing) => -oldDesc + nextAsc + gap + spacing;
        private static FixtureFace Face(int point, float scale, float asc, float desc, float line, float baseline=0)
            => new FixtureFace { pointSize=point, scale=scale, ascentLine=asc, descentLine=desc,
                lineHeight=line, baseline=baseline, capLine=asc*.75f, meanLine=asc*.5f, superscriptOffset=asc*.6f, subscriptOffset=desc*.6f, superscriptSize=.6f, subscriptSize=.6f };

        public static void Main()
        {
            var compat = new FaceLayout(typeof(FixtureFont));
            var original = new FixtureFont { faceInfo=Face(90,.8f,120,-40,166,6) };
            var yu = new FixtureFont { faceInfo=Face(52,1,42,-11,54,2) };
            var yuOriginal = yu.faceInfo;
            var before = original.faceInfo;
            Need(compat.MatchPreferred(yu, original, .8f, out var multiplier), "match original nominal line geometry");
            Need(Near(yu.faceInfo.scale*multiplier,.8f) && yu.faceInfo.pointSize == yuOriginal.pointSize,
                "preferred drawing size remains .8 and sampling point size unchanged");
            Need(Near(Asc(yu.faceInfo,multiplier),Asc(before)) && Near(Desc(yu.faceInfo,multiplier),Desc(before))
                && Near(Line(yu.faceInfo,multiplier),Line(before)), "preferred em vertical bounds and height equal reference");
            Need(Near(Baseline(yu.faceInfo),Baseline(before)), "mesh baseline (double face scale) equals reference");
            Need(Near(yu.faceInfo.capLine/52*yu.faceInfo.scale*multiplier,before.capLine/90*.8f), "capline alignment matches");
            Need(Near(yu.faceInfo.scale/yu.faceInfo.pointSize,before.scale/before.pointSize),
                "percentage line-height keeps original current-face scale/point ratio");
            Need(Near(yu.faceInfo.superscriptOffset*yu.faceInfo.scale/yu.faceInfo.pointSize,before.superscriptOffset*before.scale/before.pointSize)
                && Near(yu.faceInfo.subscriptOffset*yu.faceInfo.scale/yu.faceInfo.pointSize,before.subscriptOffset*before.scale/before.pointSize)
                && Near(yu.faceInfo.superscriptSize,before.superscriptSize) && Near(yu.faceInfo.subscriptSize,before.subscriptSize),
                "sup/sub rich text offset and size preserve original");
            Need(original.faceInfo.Equals(before), "reference remains unchanged");
            var rawScaled = yuOriginal; rawScaled.scale = .8f;
            var primary1=Face(72,1,68,-18,92);
            var primary2=Face(48,1,41,-8,52);
            foreach(var primary in new[]{primary1,primary2})
            {
                float gap=Line(primary)-(Asc(primary)-Desc(primary));
                float rawStep=Step(Desc(rawScaled),Asc(rawScaled),gap,-1.1f);
                float originalStep=Step(Desc(before),Asc(before),gap,-1.1f);
                float fixedStep=Step(Desc(yu.faceInfo,multiplier),Asc(yu.faceInfo,multiplier),gap,-1.1f);
                Need(rawStep<0 && originalStep>0 && Near(fixedStep,originalStep),
                    "negative line spacing overlap reproduced and avoided primary "+primary.pointSize);
                var a= Math.Max(Asc(primary),Asc(before)); var d=Math.Min(Desc(primary),Desc(before));
                var newA=Math.Max(Asc(primary),Asc(yu.faceInfo,multiplier)); var newD=Math.Min(Desc(primary),Desc(yu.faceInfo,multiplier));
                Need(Near(Step(d,a,gap,-.6f),Step(newD,newA,gap,-.6f)),
                    "mixed Japanese/Latin line bounds equal old primary "+primary.pointSize);
                Need(Near(Step(d,Asc(before),gap,0),Step(newD,Asc(yu.faceInfo,multiplier),gap,0)),
                    "wrap case (mixed line to Japanese line) equal old");
                // Explicit px/em line-height is independent of fallback metrics;
                // it stays exactly as provided rather than introducing a clamp.
                float percent=.75f;
                float oldExplicit=primary.lineHeight*percent*before.scale/before.pointSize;
                float newExplicit=primary.lineHeight*percent*yu.faceInfo.scale/yu.faceInfo.pointSize;
                Need(Near(oldExplicit,newExplicit) && primary.Equals(primary.pointSize==72 ? primary1 : primary2),
                    "explicit percent line height after Japanese glyph remains equal");
            }
            var invalid = new FixtureFont { faceInfo=Face(0,1,1,-1,2) };
            var keep = yu.faceInfo;
            Need(!compat.MatchPreferred(yu,invalid,.8f,out _) && keep.Equals(yu.faceInfo), "invalid metric contract no partial write");

            var legacy=new FixtureFont { faceInfo=Face(92,1,105,-25,138,3) };
            legacy.glyphLookupTable[10]=new object();
            var glyph = new FixtureCharacter{glyphIndex=10,textAsset=legacy,scale=1};
            var jpOriginal=legacy.faceInfo;
            using(var views = new LegacyLayoutViews(typeof(FixtureFont),typeof(FixtureCharacter),compat))
            {
                Need(views.TryResolve(legacy,glyph,.8f,out var newFont,out var newCharacter),"legacy route creates private view");
                var f=(FixtureFont)newFont!; var c=(FixtureCharacter)newCharacter!;
                Need(!ReferenceEquals(legacy,f)&&views.Owns(f)&&!ReferenceEquals(glyph,c),"private font and character identities");
                Need(f.atlasPopulationMode==FixtureAtlasMode.Static&&legacy.atlasPopulationMode==FixtureAtlasMode.Dynamic,
                    "display view cannot pack into original dynamic atlas");
                Need(f.instanceID!=legacy.instanceID,"view has distinct native font instance identifier");
                Need(ReferenceEquals(f.material,legacy.material)&&ReferenceEquals(f.atlasTextures[0],legacy.atlasTextures[0]),
                    "same material/atlas");
                Need(Near(c.scale*f.faceInfo.scale,.8f),"uncovered legacy glyph drawing scale .8");
                Need(Near(Asc(f.faceInfo,c.scale),Asc(jpOriginal))&&Near(Desc(f.faceInfo,c.scale),Desc(jpOriginal))
                    &&Near(Line(f.faceInfo,c.scale),Line(jpOriginal))&&Near(Baseline(f.faceInfo),Baseline(jpOriginal)),
                    "uncovered legacy glyph preserves original line/baseline bounds");
                Need(glyph.scale==1&&ReferenceEquals(glyph.textAsset,legacy)&&legacy.faceInfo.Equals(jpOriginal),
                    "legacy shared resources remain unchanged");
                Need(views.TryResolve(legacy,glyph,.8f,out var f2,out var c2)&&ReferenceEquals(f2,f)&&ReferenceEquals(c2,c),
                    "private view cached, repeated normalization idempotent");
                Need(!views.TryResolve(f,c,.8f,out _,out _),"no repeated processing of replacement font");
                Need(!views.TryResolve(original,glyph,.8f,out _,out _),"original .8 face requires no view");
            }
            var oldFont=new FixtureOldFont { faceInfo=Face(80,1,100,-25,125) };
            oldFont.glyphLookupTable[12]=new object();
            var oldCharacter=new FixtureOldCharacter{glyphIndex=12};
            var oldCompat=new FaceLayout(typeof(FixtureOldFont));
            using(var oldViews=new LegacyLayoutViews(typeof(FixtureOldFont),typeof(FixtureOldCharacter),oldCompat))
                Need(oldViews.TryResolve(oldFont,oldCharacter,.8f,out var f,out var c)
                    &&Near(((FixtureOldCharacter)c!).scale,.8f) && oldCharacter.scale==1
                    &&((FixtureOldFont)f!).GetInstanceID()!=oldFont.GetInstanceID(),
                    "actual legacy out-owner contract with no owner/instanceID properties");
            bool ownerRequired=false;
            try { using var unsupported=new LegacyLayoutViews(typeof(FixtureOldFont),typeof(FixtureOldCharacter),oldCompat,true); }
            catch(MissingMethodException){ ownerRequired=true; }
            Need(ownerRequired,"owner-based resolver rejects missing textAsset contract");
            var propertyCompat=new FaceLayout(typeof(FixturePropertyFont));
            var propertyFont=new FixturePropertyFont { faceInfo=Face(80,1,100,-25,125) };
            propertyFont.glyphLookupTable[11]=new object();
            var propertyCharacter=new FixtureCharacter{glyphIndex=11,textAsset=propertyFont};
            using(var propertyViews=new LegacyLayoutViews(typeof(FixturePropertyFont),typeof(FixtureCharacter),propertyCompat,true))
            {
                Need(propertyViews.TryResolve(propertyFont,propertyCharacter,.8f,out var f,out var c)&&
                    ReferenceEquals(((FixturePropertyFont)f!).material,propertyFont.material),
                    "newer property-based material API supported when lifetime is safe");
            }
            bool rejected=false;
            try { using var unsafeView=new LegacyLayoutViews(typeof(FixtureDestroyingFont),typeof(FixtureCharacter),
                new FaceLayout(typeof(FixtureDestroyingFont))); }
            catch(NotSupportedException){rejected=true;}
            Need(rejected,"destroying-font lifecycle rejected before any clone");
            Console.WriteLine("FONT_LAYOUT_CPU_PASS " + assertions);
        }
    }
}