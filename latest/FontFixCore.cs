using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using UnityEngine;

namespace BeatSaberJapaneseFontFix
{
    internal sealed class ObjectIdentity : IEqualityComparer<object>
    {
        public static readonly ObjectIdentity Instance = new ObjectIdentity();
        public new bool Equals(object? a, object? b) => ReferenceEquals(a, b);
        public int GetHashCode(object value) => RuntimeHelpers.GetHashCode(value);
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
            for (int i=0;i<s!.Length;i++)
            {
                uint u=s[i];
                if (char.IsHighSurrogate(s[i]) && i+1<s.Length && char.IsLowSurrogate(s[i+1]))
                    u=(uint)char.ConvertToUtf32(s[i],s[++i]);
                if (Includes(u)) return true;
            }
            return false;
        }
    }

    // The 1.47 loader and BSML use a newer TMP assembly in which faceInfo
    // belongs to TMP_Asset, CreateFontAsset has an eighth argument and glyph
    // owners may be returned on TMP_Character rather than in an out parameter.
    // Resolve these APIs once, not from a stale compile-time TMP reference.
    internal sealed class TmpApi
    {
        private const BindingFlags AnyInstance=BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic;
        private const BindingFlags AnyStatic=BindingFlags.Static|BindingFlags.Public|BindingFlags.NonPublic;
        internal readonly Type Asset, Char, Text;
        internal readonly Type Settings, Utilities;
        private readonly PropertyInfo faceInfo, faceScale, faceFamily, faceStyle;
        private readonly PropertyInfo lookup, charScale;
        private readonly PropertyInfo? charOwner, globalFallbacks, gameDefault, textValue;
        private readonly MethodInfo? setDirty;
        private readonly MethodInfo factory, pack;
        private readonly object renderMode, populationMode;
        internal readonly MethodInfo? Resolver;
        internal readonly bool OutOwner;
        internal readonly int IncludeIndex, AlternativeIndex, OwnerIndex;
        private readonly bool packHasFlag;

        private static Type Find(string name) => AppDomain.CurrentDomain.GetAssemblies()
            .Select(a=>a.GetType(name,false)).FirstOrDefault(t=>t!=null)
            ?? throw new TypeLoadException(name);
        private static PropertyInfo Prop(Type t,string n) => t.GetProperty(n,AnyInstance)
            ?? throw new MissingMemberException(t.FullName,n);
        internal TmpApi()
        {
            Asset=Find("TMPro.TMP_FontAsset");
            Char=Find("TMPro.TMP_Character");
            Text=Find("TMPro.TMP_Text");
            Settings=Find("TMPro.TMP_Settings");
            Utilities=Find("TMPro.TMP_FontAssetUtilities");
            faceInfo=Prop(Asset,"faceInfo");
            if (faceInfo.GetSetMethod(true)==null) throw new MissingMethodException("faceInfo setter");
            faceScale=Prop(faceInfo.PropertyType,"scale");
            faceFamily=Prop(faceInfo.PropertyType,"familyName");
            faceStyle=Prop(faceInfo.PropertyType,"styleName");

            lookup=Prop(Asset,"characterLookupTable");

            charScale=Prop(Char,"scale");
            charOwner=Char.GetProperty("textAsset",AnyInstance);
            globalFallbacks=Settings.GetProperty("fallbackFontAssets",AnyStatic);
            gameDefault=Settings.GetProperty("defaultFontAsset",AnyStatic);
            textValue=Text.GetProperty("text",AnyInstance);
            setDirty=Text.GetMethod("SetAllDirty",AnyInstance,null,Type.EmptyTypes,null);

            factory=Asset.GetMethods(AnyStatic).Where(m=>m.Name=="CreateFontAsset" && m.ReturnType==Asset)
                .Where(m=>{
                    var p=m.GetParameters();
                    return (p.Length==7 || (p.Length==8 && p[7].ParameterType==typeof(bool)))
                        && p[0].ParameterType==typeof(Font) && p[1].ParameterType==typeof(int)
                        && p[2].ParameterType==typeof(int) && p[3].ParameterType.IsEnum
                        && p[4].ParameterType==typeof(int) && p[5].ParameterType==typeof(int)
                        && p[6].ParameterType.IsEnum;
                }).OrderByDescending(m=>m.GetParameters().Length).FirstOrDefault()
                ?? throw new MissingMethodException("TMP CreateFontAsset");
            var fp=factory.GetParameters();
            renderMode=Enum.Parse(fp[3].ParameterType,"SDFAA");
            populationMode=Enum.Parse(fp[6].ParameterType,"Dynamic");

            pack=Asset.GetMethods(AnyInstance).Where(m=>m.Name=="TryAddCharacterInternal" && m.ReturnType==typeof(bool))
                .Where(m=>{
                    var p=m.GetParameters();
                    return (p.Length==2 || (p.Length==3 && p[2].ParameterType==typeof(bool)))
                        && p[0].ParameterType==typeof(uint) && p[1].ParameterType==Char.MakeByRefType();
                }).OrderBy(m=>m.GetParameters().Length).FirstOrDefault()
                ?? throw new MissingMethodException("TMP single-glyph atlas insertion");
            packHasFlag=pack.GetParameters().Length==3;

            // Additional flags used by newer TMP builds (for example emoji)
            // are deliberately left untouched. Match only the semantic inputs
            // and by-ref outputs that the patch uses.
            MethodInfo? resolver=null;int include=-1,alternative=-1,owner=-1;
            foreach(var m in Utilities.GetMethods(AnyStatic).Where(m=>m.Name=="GetCharacterFromFontAsset_Internal" && m.ReturnType==Char))
            {
                var p=m.GetParameters();
                if(p.Length<6 || p[0].ParameterType!=typeof(uint) || p[1].ParameterType!=Asset)continue;
                int i=Array.FindIndex(p,x=>x.ParameterType==typeof(bool)&&x.Name=="includeFallbacks");
                int a=Array.FindIndex(p,x=>x.ParameterType==typeof(bool).MakeByRefType()&&x.Name=="isAlternativeTypeface");
                if(i<0 && p[2].ParameterType==typeof(bool))i=2;
                if(a<0)
                {
                    var outs=p.Select((x,k)=>(x,k)).Where(x=>x.x.ParameterType==typeof(bool).MakeByRefType()).ToArray();
                    if(outs.Length==1)a=outs[0].k;
                }
                int o=Array.FindIndex(p,x=>x.ParameterType==Asset.MakeByRefType());
                if(i<0||a<0||(o<0&&charOwner==null))continue;
                // Reject ambiguous matches instead of patching an arbitrary
                // overload; a plain size correction remains available.
                if(resolver!=null){resolver=null;break;}
                resolver=m;include=i;alternative=a;owner=o;
            }
            Resolver=resolver;IncludeIndex=include;AlternativeIndex=alternative;OwnerIndex=owner;
            OutOwner=owner>=0;
        }
        internal static bool Alive(object? o) => o!=null && (!(o is UnityEngine.Object u) || u!=null);
        internal static string Name(object a) => (a as UnityEngine.Object)?.name ?? "";
        internal string Family(object a) => (string?)faceFamily.GetValue(faceInfo.GetValue(a),null) ?? "";
        internal string Style(object a) => (string?)faceStyle.GetValue(faceInfo.GetValue(a),null) ?? "";
        internal float FaceScale(object a) => (float)faceScale.GetValue(faceInfo.GetValue(a),null)!;
        internal float GlyphScale(object c) => (float)charScale.GetValue(c,null)!;
        internal void SetGlyphScale(object c,float value) => charScale.SetValue(c,value,null);

        internal object? Owner(object c) => charOwner?.GetValue(c,null);
        internal IDictionary? Lookup(object a) => lookup.GetValue(a,null) as IDictionary;

        internal IEnumerable? GlobalFallbacks() => globalFallbacks?.GetValue(null,null) as IEnumerable;
        internal object? DefaultFont() => gameDefault?.GetValue(null,null);
        internal UnityEngine.Object[] AllFonts() => Resources.FindObjectsOfTypeAll(Asset);

        internal object? Create(Font source)
        {
            object[] p=factory.GetParameters().Length==8
                ? new object[]{source,52,6,renderMode,4096,4096,populationMode,true}
                : new object[]{source,52,6,renderMode,4096,4096,populationMode};
            return factory.Invoke(null,p);
        }
        internal object? Pack(object a,uint u)
        {
            var table=Lookup(a);
            if (table!=null && table.Contains(u)) return table[u];
            object?[] p=packHasFlag ? new object?[]{u,null,false} : new object?[]{u,null};
            if (!(pack.Invoke(a,p) is bool ok) || !ok || p[1]==null || !Char.IsInstanceOfType(p[1])) return null;
            return p[1];
        }
        internal void RefreshJapaneseText()
        {
            if (textValue==null || setDirty==null) return;
            foreach(var t in Resources.FindObjectsOfTypeAll(Text))
            {
                if (!(t is Behaviour b) || !b.isActiveAndEnabled) continue;
                if (JapaneseCodepoints.Includes(textValue.GetValue(t,null) as string))
                    setDirty.Invoke(t,null);
            }
        }
    }

    // Generate a pair of patch methods with the actual runtime TMP return and
    // by-ref argument types. This avoids unsafe ref-object coercions and adapts
    // both the old out-owner and new textAsset-owner resolver signatures.
    internal sealed class RuntimePatcher : IDisposable
    {
        private readonly object harmony;
        private readonly MethodInfo? unpatch;
        private const string Id="jp.hoshinohito.BeatSaberJapaneseFontFix";
        internal RuntimePatcher(TmpApi api)
        {
            Type h=Find("HarmonyLib.Harmony");
            Type hm=Find("HarmonyLib.HarmonyMethod");
            harmony=Activator.CreateInstance(h,new object[]{Id})!;
            unpatch=h.GetMethod("UnpatchSelf",BindingFlags.Instance|BindingFlags.Public,null,Type.EmptyTypes,null)
                ?? throw new MissingMethodException("Harmony.UnpatchSelf");
            try
            {
                if(api.Resolver==null)throw new MissingMethodException("Compatible TMP glyph resolver"); var pair=MakeAdapters(api);
                var ctor=hm.GetConstructor(new[]{typeof(MethodInfo)}) ?? throw new MissingMethodException("HarmonyMethod(MethodInfo)");
                var patch=h.GetMethods(BindingFlags.Instance|BindingFlags.Public).FirstOrDefault(m=>{
                    var p=m.GetParameters();
                    return m.Name=="Patch" && p.Length>=3 && p[0].ParameterType==typeof(MethodBase)
                        && p[1].ParameterType==hm && p[2].ParameterType==hm;
                }) ?? throw new MissingMethodException("Harmony.Patch");
                var args=new object?[patch.GetParameters().Length];
                args[0]=api.Resolver;
                args[1]=ctor.Invoke(new object[]{pair[0]});
                args[2]=ctor.Invoke(new object[]{pair[1]});
                patch.Invoke(harmony,args);
            }
            catch { Dispose(); throw; }
        }
        private static Type Find(string n) => AppDomain.CurrentDomain.GetAssemblies()
            .Select(a=>a.GetType(n,false)).FirstOrDefault(t=>t!=null)
            ?? Assembly.Load("0Harmony").GetType(n,true)!;

        private static MethodInfo[] MakeAdapters(TmpApi api)
        {
            var assembly=AppDomain.CurrentDomain.DefineDynamicAssembly(
                new AssemblyName("JapaneseFontFix.Resolver."+Guid.NewGuid().ToString("N")),AssemblyBuilderAccess.Run);
            var type=assembly.DefineDynamicModule("Patch").DefineType("ResolverPatch",
                TypeAttributes.Public|TypeAttributes.Abstract|TypeAttributes.Sealed);
            Type b=typeof(bool).MakeByRefType(), c=api.Char.MakeByRefType(), a=api.Asset.MakeByRefType();
            Type[] pts=api.OutOwner
                ? new[]{typeof(uint),api.Asset,typeof(bool),b,a,c}
                : new[]{typeof(uint),api.Asset,typeof(bool),b,c};
            var pre=type.DefineMethod("Prefix",MethodAttributes.Public|MethodAttributes.Static,typeof(bool),pts);
            string[] names=api.OutOwner ? new[]{"__0","__1","__"+api.IncludeIndex,"__"+api.AlternativeIndex,"__"+api.OwnerIndex,"__result"}
                                         : new[]{"__0","__1","__"+api.IncludeIndex,"__"+api.AlternativeIndex,"__result"};
            for(int i=0;i<names.Length;i++) pre.DefineParameter(i+1,ParameterAttributes.None,names[i]);
            var il=pre.GetILGenerator();
            LocalBuilder result=il.DeclareLocal(typeof(object)), font=il.DeclareLocal(typeof(object));
            Label original=il.DefineLabel();
            il.Emit(OpCodes.Ldarg_0); il.Emit(OpCodes.Ldarg_1); il.Emit(OpCodes.Ldarg_2);
            il.Emit(OpCodes.Ldloca_S,result); il.Emit(OpCodes.Ldloca_S,font);
            il.Emit(OpCodes.Call,typeof(ResolverBridge).GetMethod(nameof(ResolverBridge.TryPreferred))!);
            il.Emit(OpCodes.Brfalse,original);
            il.Emit(OpCodes.Ldarg_S,(byte)(pts.Length-1)); il.Emit(OpCodes.Ldloc,result);
            il.Emit(OpCodes.Castclass,api.Char); il.Emit(OpCodes.Stind_Ref);
            il.Emit(OpCodes.Ldarg_3); il.Emit(OpCodes.Ldc_I4_0); il.Emit(OpCodes.Stind_I1);
            if(api.OutOwner)
            {
                il.Emit(OpCodes.Ldarg_S,(byte)4); il.Emit(OpCodes.Ldloc,font);
                il.Emit(OpCodes.Castclass,api.Asset); il.Emit(OpCodes.Stind_Ref);
            }
            il.Emit(OpCodes.Ldc_I4_0); il.Emit(OpCodes.Ret);
            il.MarkLabel(original); il.Emit(OpCodes.Ldc_I4_1); il.Emit(OpCodes.Ret);

            Type[] qts=api.OutOwner ? new[]{typeof(uint),a,c} : new[]{typeof(uint),c};
            var post=type.DefineMethod("Postfix",MethodAttributes.Public|MethodAttributes.Static,typeof(void),qts);
            post.DefineParameter(1,ParameterAttributes.None,"__0");
            if(api.OutOwner) post.DefineParameter(2,ParameterAttributes.None,"__"+api.OwnerIndex);
            post.DefineParameter(qts.Length,ParameterAttributes.None,"__result");
            il=post.GetILGenerator();
            var postFont=il.DeclareLocal(typeof(object));
            var postChar=il.DeclareLocal(typeof(object));
            if(api.OutOwner){il.Emit(OpCodes.Ldarg_1);il.Emit(OpCodes.Ldind_Ref);}
            else il.Emit(OpCodes.Ldnull);
            il.Emit(OpCodes.Stloc,postFont);
            il.Emit(OpCodes.Ldarg_S,(byte)(qts.Length-1));il.Emit(OpCodes.Ldind_Ref);il.Emit(OpCodes.Stloc,postChar);
            il.Emit(OpCodes.Ldarg_0);il.Emit(OpCodes.Ldloca_S,postFont);il.Emit(OpCodes.Ldloca_S,postChar);
            il.Emit(OpCodes.Call,typeof(ResolverBridge).GetMethod(nameof(ResolverBridge.After))!);
            if(api.OutOwner){il.Emit(OpCodes.Ldarg_1);il.Emit(OpCodes.Ldloc,postFont);il.Emit(OpCodes.Castclass,api.Asset);il.Emit(OpCodes.Stind_Ref);}
            il.Emit(OpCodes.Ldarg_S,(byte)(qts.Length-1));il.Emit(OpCodes.Ldloc,postChar);
            il.Emit(OpCodes.Castclass,api.Char);il.Emit(OpCodes.Stind_Ref);il.Emit(OpCodes.Ret);
            var t=type.CreateType();
            return new[]{t.GetMethod("Prefix")!,t.GetMethod("Postfix")!};
        }
        public void Dispose() { try { unpatch?.Invoke(harmony,null); } catch {} }
    }

    public static class ResolverBridge
    {
        internal static FontFixCore? Current;
        public static bool TryPreferred(uint unicode,object source,bool includeFallbacks,out object? character,out object? font)
        {
            character=null;font=null;
            var c=Current;
            if(c==null || !includeFallbacks || !JapaneseCodepoints.Includes(unicode)) return false;
            return c.Preferred(unicode,source,out character,out font);
        }
        public static void After(uint unicode,ref object? font,ref object? character)
        {
            if(character!=null && JapaneseCodepoints.Includes(unicode)) Current?.NormalizeResult(ref font,ref character);
        }
    }

    internal sealed class FontFixCore:IDisposable
    {
        internal const float TargetScale=.8f;
        private readonly Action<string> log;
        private FaceLayout? faceLayout;
        private LegacyLayoutViews? legacyViews;

        private readonly HashSet<object> sharedFallbacks=new HashSet<object>(ObjectIdentity.Instance);
        private readonly HashSet<object> primaryFonts=new HashSet<object>(ObjectIdentity.Instance);
        private readonly HashSet<uint> unavailable=new HashSet<uint>();
        private readonly HashSet<object> preferredScaled=new HashSet<object>(ObjectIdentity.Instance);
        private float preferredGlyphMultiplier=1f;
        private TmpApi? api;
        private RuntimePatcher? patcher;
        private object? owned;
        private Font? ownedFont;
        private bool disposed, installed, warned, legacyLayoutRefreshed;
        private int attempts;
        private readonly bool tryYu;
        internal object? PreferredFont=>owned;
        internal bool PatchReady=>patcher!=null;
        internal FontFixCore(Action<string> log,bool tryYu=true) { this.log=log; this.tryYu=tryYu; }
        internal void Install()
        {
            if(installed||disposed)return;
            installed=true;
            if(ResolverBridge.Current!=null)throw new InvalidOperationException("A font fix is already active");
            TryInitializeApi();
        }

        // TMP can be loaded after the plugin starts. Retry at the existing
        // menu refresh points rather than permanently disabling the mod.
        private void TryInitializeApi()
        {
            if(disposed||api!=null)return;
            try { api=new TmpApi(); }
            catch(Exception e) { if(!warned){warned=true;log("Waiting for compatible TextMeshPro API: "+e.GetType().Name);} return; }
            ResolverBridge.Current=this;
            try
            {
                faceLayout = new FaceLayout(api.Asset);
                legacyViews = new LegacyLayoutViews(api.Asset, api.Char, faceLayout, !api.OutOwner);
            }
            catch(Exception e){ log("Legacy layout view unavailable; original fallback retained: " + e.GetType().Name); }
            try
            {
                patcher=new RuntimePatcher(api);
                log("Japanese glyph resolver installed ("+api.Resolver!.GetParameters().Length+" parameters)");
            }
            catch(Exception e) { log("Resolver not compatible; original fonts retained: "+e.GetType().Name); }
        }

        private bool IsTeko(object a)
        {
            return TmpApi.Name(a).StartsWith("Teko-",StringComparison.OrdinalIgnoreCase)
                || string.Equals(api!.Family(a),"Teko",StringComparison.OrdinalIgnoreCase);
        }
        private bool IsKnownCjk(object a)
        {
            string n=TmpApi.Name(a), f=api!.Family(a);
            return n.StartsWith("NotoSansJP-",StringComparison.OrdinalIgnoreCase)
                || n.StartsWith("NotoSansKR-",StringComparison.OrdinalIgnoreCase)
                || n.StartsWith("SourceHanSansCN-",StringComparison.OrdinalIgnoreCase)
                || f.Equals("Noto Sans JP",StringComparison.OrdinalIgnoreCase)
                || f.Equals("Noto Sans KR",StringComparison.OrdinalIgnoreCase)
                || f.Equals("Source Han Sans CN",StringComparison.OrdinalIgnoreCase);
        }
        private bool Primary(object a)=>IsTeko(a)||primaryFonts.Contains(a);
        private bool Established(object a)=>Primary(a)||IsKnownCjk(a)||sharedFallbacks.Contains(a);
        private bool Legacy(object a)=>TmpApi.Alive(a)&&!ReferenceEquals(a,owned)&&legacyViews?.Owns(a)!=true&&!Primary(a)
            &&(IsKnownCjk(a)||sharedFallbacks.Contains(a));
        private void Warn(Exception e)
        {
            if(!warned){warned=true;log("Japanese font lookup returned to original fonts: "+e.GetType().Name);}
        }
        internal bool Preferred(uint u,object source,out object? character,out object? font)
        {
            character=null;font=null;
            if(disposed||api==null||patcher==null||!TmpApi.Alive(owned)||!TmpApi.Alive(source)
                ||!api.Asset.IsInstanceOfType(source)||unavailable.Contains(u))return false;
            try
            {
                if(!Established(source)||ReferenceEquals(source,owned)||legacyViews?.Owns(source)==true)return false;
                if(Primary(source)&&api.Lookup(source)?.Contains(u)==true)return false;
                var c=api.Pack(owned!,u);
                if(c==null||(!api.OutOwner && !ReferenceEquals(api.Owner(c),owned)))
                { unavailable.Add(u); return false; }
                ScalePreferred(c);character=c;font=owned;return true;
            }
            catch(Exception e){unavailable.Add(u);Warn(e);return false;}
        }

        private void ScalePreferred(object c)
        {
            if(preferredScaled.Add(c))api!.SetGlyphScale(c,api.GlyphScale(c)*preferredGlyphMultiplier);
        }
        internal void NormalizeResult(ref object? font, ref object? c)
        {
            if(disposed||api==null||legacyViews==null||c==null)return;
            try
            {
                var f=font??api.Owner(c);
                if(TmpApi.Alive(f)&&api.Asset.IsInstanceOfType(f)&&Legacy(f!) &&
                    legacyViews.TryResolve(f!, c, TargetScale, out var view, out var character))
                {
                    font=view;
                    c=character;
                }
            }
            catch(Exception e){Warn(e);}
        }
        private object? FindLayoutReference()
        {
            return api!.AllFonts()
                .Where(a=>Legacy(a)&&(IsKnownCjk(a)||(api.Lookup(a)?.Contains(0x65e5u)==true&&api.Lookup(a)?.Contains(0x3042u)==true)))
                .OrderByDescending(a=>TmpApi.Name(a).StartsWith("NotoSansJP-", StringComparison.OrdinalIgnoreCase)
                    || api.Family(a).Equals("Noto Sans JP",StringComparison.OrdinalIgnoreCase))
                .ThenBy(a=>TmpApi.Name(a),StringComparer.Ordinal)
                .FirstOrDefault();
        }
        private void RememberFonts()
        {
            try
            {
                var f=api!.DefaultFont();
                if(TmpApi.Alive(f)&&!ReferenceEquals(f,owned)&&!IsKnownCjk(f!))primaryFonts.Add(f!);
                var bsml=AppDomain.CurrentDomain.GetAssemblies().Select(a=>a.GetType("BeatSaberMarkupLanguage.BeatSaberUI",false)).FirstOrDefault(t=>t!=null);
                var m=bsml?.GetProperty("MainTextFont",BindingFlags.Public|BindingFlags.Static)?.GetValue(null,null);
                if(TmpApi.Alive(m)&&api.Asset.IsInstanceOfType(m)&&!IsKnownCjk(m!))primaryFonts.Add(m!);
                var fs=api.GlobalFallbacks();
                if(fs!=null)foreach(var a in fs)
                    if(TmpApi.Alive(a)&&api.Asset.IsInstanceOfType(a)&&!Primary(a!)&&!ReferenceEquals(a,owned)&&legacyViews?.Owns(a!)!=true)sharedFallbacks.Add(a!);
            }
            catch {}
        }
        internal int Refresh()
        {
            if(disposed)return 0;
            if(api==null)TryInitializeApi();
            if(api==null)return 0;
            int count=0;bool newFont=false;
            try
            {
                RememberFonts();
                if(tryYu&&patcher!=null&&!TmpApi.Alive(owned)&&attempts<6)
                {
                    attempts++;
                    newFont=TryCreatePreferred();
                    if(!newFont&&attempts==6)log("Yu Gothic not available; original CJK fonts remain.");
                }
                sharedFallbacks.RemoveWhere(x=>!TmpApi.Alive(x));
                primaryFonts.RemoveWhere(x=>!TmpApi.Alive(x));
                if(newFont||(legacyViews!=null&&!legacyLayoutRefreshed)){legacyLayoutRefreshed=true;api.RefreshJapaneseText();}
                count=newFont?1:0;
            }
            catch(Exception e){Warn(e);}
            return count;
        }

        private static readonly string[] Candidates={"Yu Gothic UI","Yu Gothic","游ゴシック UI","游ゴシック","Yu Gothic UI Regular","Yu Gothic Medium"};
        private static bool IsYu(string n)=>n.StartsWith("Yu Gothic",StringComparison.OrdinalIgnoreCase)||n.StartsWith("游ゴシック",StringComparison.OrdinalIgnoreCase);
        private bool TryCreatePreferred()
        {
            try
            {
                var names=Font.GetOSInstalledFontNames();
                foreach(var requested in Candidates)
                {
                    string? actual=names.FirstOrDefault(n=>n.Equals(requested,StringComparison.OrdinalIgnoreCase));
                    if(actual==null)continue;
                    Font? f=null;
                    try { f=Font.CreateDynamicFontFromOSFont(actual,52);if(f!=null&&Accept(f,true))return true; }catch{}
                    if(f!=null)UnityEngine.Object.Destroy(f);
                }
                var paths=Font.GetPathsToOSFonts();
                foreach(var name in new[]{"YuGothM.ttc","YuGothR.ttc","YuGothB.ttc","YuGothL.ttc"})
                {
                    string? path=paths.FirstOrDefault(p=>System.IO.Path.GetFileName(p).Equals(name,StringComparison.OrdinalIgnoreCase));
                    if(path==null)continue;
                    Font? f=null;
                    try { f=new Font(path);if(f!=null&&Accept(f,true))return true; }catch{}
                    if(f!=null)UnityEngine.Object.Destroy(f);
                }
            }
            catch {}
            // Optional existing BSML font catalog (no hard dependency).
            try
            {
                var fm=AppDomain.CurrentDomain.GetAssemblies().Select(a=>a.GetType("BeatSaberMarkupLanguage.FontManager",false)).FirstOrDefault(t=>t!=null);
                var get=fm?.GetMethod("TryGetFontByFamily",BindingFlags.Public|BindingFlags.Static,null,
                    new[]{typeof(string),typeof(Font).MakeByRefType(),typeof(string),typeof(bool)},null);
                if(get!=null)foreach(var n in Candidates)
                {
                    object?[] args={n,null,"Regular",true};
                    if(get.Invoke(null,args) is bool ok&&ok&&args[1] is Font f&&f!=null&&Accept(f,false))return true;
                }
            }
            catch {}
            return false;
        }
        private bool Accept(Font source,bool ownSource)
        {
            object? created=null;
            try
            {
                created=api!.Create(source);
                if(!TmpApi.Alive(created)||!IsYu(api.Family(created!)))return false;
                var a=api.Pack(created!,0x65e5);var b=api.Pack(created!,0x3042);
                if(a==null||b==null)return false;
                var reference=FindLayoutReference();
                if(reference==null||faceLayout==null||
                    !faceLayout.MatchPreferred(created!,reference,TargetScale,out var glyphMultiplier)||
                    Math.Abs(api.FaceScale(created!)*glyphMultiplier-TargetScale)>1e-5f)return false;
                preferredGlyphMultiplier=glyphMultiplier;
                preferredScaled.Clear();
                ScalePreferred(a);ScalePreferred(b);
                if(!api.OutOwner&&(!ReferenceEquals(api.Owner(a),created)||!ReferenceEquals(api.Owner(b),created)))return false;
                if(created is UnityEngine.Object u){u.name="BeatSaberJapaneseFontFix - Yu Gothic";u.hideFlags=HideFlags.DontSave;}
                owned=created; if(ownSource)ownedFont=source;unavailable.Clear();
                log("Japanese preferred face: "+api.Family(created!)+" / "+api.Style(created!)+", effective glyph scale="+(api.FaceScale(created!)*preferredGlyphMultiplier)+", line metrics from "+TmpApi.Name(reference));
                created=null;return true;
            }
            catch{return false;}
            finally{if(created is UnityEngine.Object o&&o!=null)UnityEngine.Object.Destroy(o);}
        }
        public void Dispose()
        {
            if(disposed)return;
            disposed=true;
            patcher?.Dispose();patcher=null;
            if(ReferenceEquals(ResolverBridge.Current,this))ResolverBridge.Current=null;
            legacyViews?.Dispose();legacyViews=null;
            sharedFallbacks.Clear();primaryFonts.Clear();unavailable.Clear();preferredScaled.Clear();
            if(owned is UnityEngine.Object o&&o!=null)UnityEngine.Object.Destroy(o);
            if(ownedFont!=null)UnityEngine.Object.Destroy(ownedFont);
            owned=null;ownedFont=null;
        }
    }
}
