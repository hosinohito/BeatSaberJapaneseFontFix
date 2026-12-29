using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;
using IPA;

namespace SongRowFix
{
    [Plugin(RuntimeOptions.SingleStartInit)]
    public sealed class Plugin
    {
        const string Owner="jp.hoshinohito.SongRowFix";
        static readonly BindingFlags Flags=BindingFlags.Instance|BindingFlags.Static|BindingFlags.Public|BindingFlags.NonPublic;
        static Plugin active;
        readonly IPA.Logging.Logger log;
        readonly Dictionary<object,Entry> rows=new Dictionary<object,Entry>(ReferenceComparer.Instance);
        readonly HashSet<Entry> pending=new HashSet<Entry>();
        sealed class ReferenceComparer : IEqualityComparer<object>
        {
            internal static readonly ReferenceComparer Instance=new ReferenceComparer();
            public new bool Equals(object a,object b)=>ReferenceEquals(a,b);
            public int GetHashCode(object o)=>RuntimeHelpers.GetHashCode(o);
        }
        static readonly Dictionary<Type,Dictionary<string,MemberInfo>> ReadCache=new Dictionary<Type,Dictionary<string,MemberInfo>>();
        static readonly Dictionary<string,Type> TypeCache=new Dictionary<string,Type>(StringComparer.Ordinal);
        object harmony;
        Type harmonyType,harmonyMethodType;
        EventInfo canvasEvent;
        Delegate canvasDelegate;
        int reports,errors;
        bool processing;
        sealed class Entry
        {
            public object Label, LevelId;
            public string Raw, Expected, Effective;
            public int Depth, Attempts;
            public bool Repairing, Adjusted, Failed;
            public object BaseSize, OldSize, OldAuto, OldOverflow, OldWrap;
            public float MeasuredWidth,MeasuredHeight,AvailableWidth,AvailableHeight;
            public StringBuilder Trace;
        }

        [Init] public Plugin(IPA.Logging.Logger logger){log=logger;}
        [OnStart] public void Start()
        {
            string stage="resolve";
            try
            {
                active=this;
                harmonyType=Resolve("HarmonyLib.Harmony","0Harmony");
                harmonyMethodType=Resolve("HarmonyLib.HarmonyMethod","0Harmony");
                var cell=Resolve("LevelListTableCell","Main");
                var tmp=Resolve("TMPro.TextMeshProUGUI","Unity.TextMeshPro");
                var canvas=Resolve("UnityEngine.Canvas","UnityEngine.UIModule");
                if(harmonyType==null||harmonyMethodType==null||cell==null||tmp==null||canvas==null)
                    throw new InvalidOperationException("Required runtime type unavailable");
                stage="validate TMP and cell";
                if(Find("DotSongRowFix.Plugin")!=null)
                    throw new InvalidOperationException("Remove DotSongRowFix.dll before installing SongRowFix.dll");
                bool modern=HasModernShape(tmp), legacy=HasLegacyShape(tmp);
#if SONGROW_ADAPTIVE
                if(!modern)throw new InvalidOperationException("Adaptive requires the modern TMP API");
#else
                if(!legacy||modern)throw new InvalidOperationException("Legacy requires the Beat Saber 1.29.1 TMP API");
#endif
                if(FindMethod(tmp,"GenerateTextMesh",Type.EmptyTypes)==null ||
                   FindMethod(tmp,"ClearMesh",Type.EmptyTypes)==null ||
                   FindField(tmp,"m_fontSizeBase")==null ||
                   FindField(tmp,"m_marginWidth")==null || FindField(tmp,"m_marginHeight")==null ||
                   !HasRequiredLayoutProperties(tmp) ||
                   FindField(cell,"_songNameText")==null)
                    throw new InvalidOperationException("TMP or song title cell shape unavailable");
                var bind=FindBinding(cell);
                if(bind==null)throw new InvalidOperationException("Compatible song list binding unavailable");
                harmony=Activator.CreateInstance(harmonyType,Owner);
                stage="bind";
                Patch(bind,nameof(BindBefore),nameof(BindAfter));
                stage="generate";
                Patch(FindMethod(tmp,"GenerateTextMesh",Type.EmptyTypes),nameof(GenerateBefore),nameof(GenerateAfter));
                stage="canvas";
                canvasEvent=canvas.GetEvent("willRenderCanvases",Flags)??throw new InvalidOperationException("Canvas event unavailable");
                canvasDelegate=Delegate.CreateDelegate(canvasEvent.EventHandlerType,this,GetType().GetMethod(nameof(OnCanvas),Flags));
                canvasEvent.AddEventHandler(null,canvasDelegate);
                log.Info("SONGROWFIX v0.1.0-alpha.1 installed: verified runtime bind and TMP generation hooks");
            }
            catch(Exception ex){log.Warn("SONGROWFIX init "+stage+" "+Error(ex));Exit();}
        }

        // Select only the API shapes observed on public signature references
        // and the game's actual 1.29.1 DLL; fail before patching if the shape differs.
        static bool HasLegacyShape(Type tmp)
        {
            var buffer=FindField(tmp,"m_TextParsingBuffer");
            return FindMethod(tmp,"SetText",new[]{typeof(string)})!=null &&
                   FindMethod(tmp,"ForceMeshUpdate",Type.EmptyTypes)!=null &&
                   FindField(tmp,"m_isInputParsingRequired")!=null &&
                   BufferShape(buffer);
        }
        static bool HasModernShape(Type tmp)
        {
            var buffer=FindField(tmp,"m_TextProcessingArray");
            return FindMethod(tmp,"SetText",new[]{typeof(string),typeof(bool)})!=null &&
                   FindMethod(tmp,"ForceMeshUpdate",new[]{typeof(bool),typeof(bool)})!=null &&
                   BufferShape(buffer);
        }
        static bool BufferShape(FieldInfo f)
        {
            if(f==null||!f.FieldType.IsArray)return false;
            var el=f.FieldType.GetElementType();
            return el!=null && (FindField(el,"unicode")!=null||FindProperty(el,"unicode")!=null) &&
                   (FindField(el,"stringIndex")!=null||FindProperty(el,"stringIndex")!=null);
        }
        static bool HasRequiredLayoutProperties(Type t)
        {
            foreach(string n in new[]{"text","enableAutoSizing","enableWordWrapping","fontSize","overflowMode"})
            {var p=FindProperty(t,n);if(p?.GetSetMethod(true)==null||p.GetGetMethod(true)==null)return false;}
            var mode=FindProperty(t,"overflowMode").PropertyType;
            return mode.IsEnum&&Enum.IsDefined(mode,"Overflow");
        }
        static MethodInfo FindBinding(Type cell)
        {
            var found=cell.GetMethods(Flags).Where(m=>
            {
                if(m.Name!="SetDataFromLevelAsync"||m.IsStatic||m.ReturnType!=typeof(void))return false;
                var a=m.GetParameters();if(a.Length!=4&&a.Length!=5)return false;
                var n=a[0].ParameterType.Name;
                return (n=="IPreviewBeatmapLevel"||n=="BeatmapLevel")&&a.Skip(1).All(p=>p.ParameterType==typeof(bool));
            }).ToArray();
            return found.Length==1?found[0]:null;
        }
        static Array InputBuffer(object label)
        {
            return Read(label,"m_TextParsingBuffer") as Array ?? Read(label,"m_TextProcessingArray") as Array;
        }
        static void GenerateFromText(object label,string value)
        {
            if(HasModernShape(label.GetType()))
            {
                Invoke(label,"SetText",new[]{typeof(string),typeof(bool)},value,true);
                Invoke(label,"ForceMeshUpdate",new[]{typeof(bool),typeof(bool)},false,true);
            }
            else
            {
                Invoke(label,"SetText",new[]{typeof(string)},value);
                SetField(label,"m_isInputParsingRequired",true);
                Invoke(label,"ForceMeshUpdate",Type.EmptyTypes);
            }
        }
        [OnExit] public void Exit()
        {
            active=null;
            try{if(canvasDelegate!=null)canvasEvent.RemoveEventHandler(null,canvasDelegate);}catch{}
            canvasDelegate=null;
            try
            {
                if(harmony!=null)
                {
                    var unpatch=harmonyType.GetMethods(Flags).SingleOrDefault(m=>m.Name=="UnpatchAll"&&m.GetParameters().Length==1&&m.GetParameters()[0].ParameterType==typeof(string));
                    if(unpatch!=null)unpatch.Invoke(unpatch.IsStatic?null:harmony,new object[]{Owner});
                }
            }catch{}
            rows.Clear();pending.Clear();
        }

        private void Patch(MethodInfo target,string pre,string post)
        {
            var m=harmonyType.GetMethods(Flags).First(x=>x.Name=="Patch"&&x.GetParameters().Length>=3&&typeof(MethodBase).IsAssignableFrom(x.GetParameters()[0].ParameterType));
            var args=new object[m.GetParameters().Length];args[0]=target;
            args[1]=Activator.CreateInstance(harmonyMethodType,GetType().GetMethod(pre,Flags));
            args[2]=Activator.CreateInstance(harmonyMethodType,GetType().GetMethod(post,Flags));
            m.Invoke(harmony,args);
        }

        public static void BindBefore(object __instance,object[] __args)
        {try{active?.Before(__instance,__args);}catch(Exception e){active?.Fault("bind-before",e);}}
        public static void BindAfter(object __instance,object[] __args)
        {try{active?.After(__instance,__args);}catch(Exception e){active?.Fault("bind-after",e);}}
        public static void GenerateBefore(object __instance)
        {
            var self=active;if(self==null||!self.rows.TryGetValue(__instance,out var e)||e.Repairing)return;
            e.Depth++;
        }
        public static void GenerateAfter(object __instance)
        {
            try{active?.Generated(__instance);}catch(Exception ex){active?.Fault("generate",ex);}
        }

        void Before(object cell,object[] args)
        {
            var label=Read(cell,"_songNameText"); if(label==null || !rows.TryGetValue(label,out var e))return;
            object levelId=LevelId(args);
            // Same level's async request can short-circuit: don't restore a working repair.
            if(levelId!=null && Equals(levelId,e.LevelId))return;
            pending.Remove(e);
            Restore(e);
            rows.Remove(label);
        }

        void After(object cell,object[] args)
        {
            object label=Read(cell,"_songNameText");if(label==null)return;
            string raw=Text(label);
            string expected=ReadStringArg(args,"songName");
            if(string.IsNullOrWhiteSpace(raw)||string.IsNullOrWhiteSpace(expected))return;
            object levelId=LevelId(args);
            if(rows.TryGetValue(label,out var old))
            {
                if(Equals(old.LevelId,levelId) && expected==old.Expected && (raw==old.Effective||raw==old.Raw))
                {
                    if(raw!=old.Effective && old.Attempts>0 && !old.Failed) SetProperty(label,"text",old.Effective);
                    return;
                }
                pending.Remove(old);Restore(old);rows.Remove(label);
            }
            if(rows.Count>=128)
            {
                foreach(var key in rows.Where(p=>!Alive(p.Key)).Select(p=>p.Key).ToArray())
                {pending.Remove(rows[key]);rows.Remove(key);}
                if(rows.Count>=128)return;
            }
            rows.Add(label,new Entry{Label=label,LevelId=levelId,Raw=raw,Effective=raw,Expected=expected});
        }

        void Generated(object label)
        {
            if(!rows.TryGetValue(label,out var e)||e.Repairing)return;
            if(e.Depth>0)e.Depth--;
            if(e.Depth!=0)return; // Ignore recursive autosize attempts until the outer call returns.
            if(e.Attempts!=0||e.Failed)return; if(Count(label)>0){pending.Remove(e);return;} if(Text(label)!=e.Effective||string.IsNullOrWhiteSpace(e.Raw)||!Alive(label)||!Active(label))return;
            // This is the observed failure: current nonempty row has no generated characters.
            // Only defer after a real generation attempt; never touch normal rows or empty titles.
            pending.Add(e);
        }

        void OnCanvas()
        {
            if(processing||pending.Count==0)return;
            processing=true;
            try
            {
                foreach(var e in pending.ToArray())
                {
                    pending.Remove(e);
                    if(!Alive(e.Label)||!Active(e.Label)||Text(e.Label)!=e.Effective||Count(e.Label)>0)continue;
                    e.Repairing=true; e.Trace=new StringBuilder(); try{Repair(e);}catch(Exception ex){e.Failed=true;Fault("repair",ex);try{Erase(e.Label);}catch{}}
                    finally{e.Repairing=false;e.Depth=0; if(e.Trace!=null)Say(e.Trace.ToString()); e.Trace=null;}
                }
            }
            finally{processing=false;}
        }

        void Repair(Entry e)
        {
            object t=e.Label;
            var buffer=InputBuffer(t);
            int first=buffer!=null&&buffer.Length>0 ? Int(Read(buffer.GetValue(0),"unicode")) : -1;
            Trace(e,"zero titleLength="+e.Expected.Length+" total="+Int(Read(t,"m_totalCharacterCount"))+
                " bufFirstNonzero="+(first>0)+" loop="+Int(Read(t,"loopCountA"))+" auto="+Read(t,"enableAutoSizing")+
                " size="+F(Read(t,"fontSize"))+" width="+F(Read(t,"m_marginWidth"))+
                " height="+F(Read(t,"m_marginHeight"))+" overflow="+Read(t,"overflowMode"));
            SaveSettings(e);
            var mode=Read(t,"overflowMode");
            float original=Float(e.OldSize);
            if(mode==null||!Enum.IsDefined(mode.GetType(),"Overflow")||!FinitePositive(original))
            {e.Failed=true;Erase(t);Trace(e,"unrecovered: missing row layout settings");return;}

            // The real failed rows have autosize disabled and fixed size 4. Ellipsis in
            // legacy TMP can clear the output before the main mesh generation. Bypass it
            // locally, generate the actual content, and fit measured glyph geometry.
            SetProperty(t,"overflowMode",Enum.Parse(mode.GetType(),"Overflow"));
            SetProperty(t,"enableWordWrapping",false);
            SetProperty(t,"enableAutoSizing",false);
            SetProperty(t,"fontSize",original);
            if(Try(e,"overflow-single-line",e.Raw))return;

            float scale=ScaleToFit(e.MeasuredWidth,e.MeasuredHeight,e.AvailableWidth,e.AvailableHeight);
            if(!FinitePositive(scale))scale=0.70f;
            float floor=original*0.55f;
            float heightScale=FinitePositive(e.MeasuredHeight)&&FinitePositive(e.AvailableHeight)?
                e.AvailableHeight/e.MeasuredHeight*0.97f:1f;
            if(heightScale<0.55f)floor=Math.Max(original*0.25f,original*heightScale);
            float smaller=Math.Min(original*0.98f,Math.Max(floor,original*scale));
            if(FinitePositive(smaller)&&smaller<original)
            {
                SetProperty(t,"fontSize",smaller);
                if(Try(e,"overflow-fit-size",e.Raw))return;
            }

            // At this point a smaller size still didn't fit. Preserve the song-name
            // prefix, never a different row's stale mesh. Prefer manual grapheme
            // truncation to TMP's failing built-in ellipsis mode.
            string title=e.Expected;
            int[] starts=StringInfo.ParseCombiningCharacters(title);
            if(starts.Length>1 && title.IndexOf('<')<0)
            {
                float w=e.MeasuredWidth,h=e.MeasuredHeight;
                float aw=e.AvailableWidth,ah=e.AvailableHeight;
                if(FinitePositive(h)&&FinitePositive(ah)&&h>ah)
                {
                    float next=Float(Read(t,"fontSize"))*Math.Min(0.90f,ah/h*0.97f);
                    if(FinitePositive(next))SetProperty(t,"fontSize",Math.Max(original*0.20f,next));
                }
                int take=FinitePositive(w)&&FinitePositive(aw)?
                    Math.Max(1,Math.Min(starts.Length-1,(int)Math.Floor(starts.Length*aw/w*0.80f))):
                    Math.Max(1,starts.Length/2);
                for(int k=0;k<3&&take>=1&&e.Attempts<5;k++)
                {
                    string shortened=title.Substring(0,starts[take])+"\u2026";
                    if(Try(e,"overflow-manual-ellipsis",shortened))return;
                    if(take==1)break;
                    float ratio=ScaleToFit(e.MeasuredWidth,e.MeasuredHeight,e.AvailableWidth,e.AvailableHeight);
                    int next=FinitePositive(ratio)?(int)Math.Floor(take*Math.Min(0.80f,ratio)):take/2;
                    take=Math.Max(1,Math.Min(take-1,next));
                }
            }
            e.Failed=true;
            Erase(t);
            Trace(e,"unrecovered: no fit with current title; old geometry removed");
        }

        bool Try(Entry e,string step,string text)
        {
            if(++e.Attempts>5)return false;
            object t=e.Label;
            Erase(t);
            if(Text(t)!=text)SetProperty(t,"text",text);
            e.Effective=text;
            GenerateFromText(t,text);
            int count=Count(t),visible=Visible(t),used=UsedVertices(t);
            string parsed=Parsed(t);
            string expected=WithoutGameSizeMarkup(text);
            string normalizedParsed=parsed.TrimEnd();
            bool exact=normalizedParsed==expected.TrimEnd();
            bool prefix=MatchesPrefix(normalizedParsed,expected.TrimEnd());
            int replacements=0; bool glyphMapping=false;
            if(!exact&&!prefix) glyphMapping=ValidateGlyphMapping(t,text,out replacements);
            bool extent=MeasureVisible(t,out float width,out float height);
            e.MeasuredWidth=width;e.MeasuredHeight=height;
            e.AvailableWidth=Float(Read(t,"m_marginWidth"));e.AvailableHeight=Float(Read(t,"m_marginHeight"));
            bool fit=extent&&Fits(width,height,e.AvailableWidth,e.AvailableHeight);
            bool accepted=count>0&&visible>0&&used>0&&(exact||prefix||glyphMapping)&&fit;
            Trace(e,"attempt="+step+" chars="+count+" visible="+visible+" vertices="+used+" exact="+exact+" prefix="+prefix+" mapped="+glyphMapping+" replacements="+replacements+
                " size="+F(Read(t,"fontSize"))+" extent="+F(width)+"x"+F(height)+
                " available="+F(e.AvailableWidth)+"x"+F(e.AvailableHeight)+" fit="+fit+" result="+(accepted?"current-title":"retry"));
            return accepted;
        }

        static bool ValidateGlyphMapping(object label,string raw,out int replaced)
        {
            replaced=0;
            object ti=Read(label,"textInfo");var chars=Read(ti,"characterInfo") as Array;
            int n=Int(Read(ti,"characterCount"));
            var buffer=InputBuffer(label);
            if(chars==null||buffer==null||n<=0||n>chars.Length||n>4096||raw==null)return false;
            // TMP's characterInfo.character is only UTF-16 char. Use actual glyph Unicode
            // and the source range preserved by the real legacy SetArraySizes implementation.
            // Only permit a substitution when TMP's own parsed buffer agrees with it.
            var source=new Dictionary<int,int>();
            for(int i=0;i<Math.Min(buffer.Length,16384);i++)
            {
                object u=buffer.GetValue(i);int cp=Int(Read(u,"unicode"));
                int ix=Int(Read(u,"stringIndex")); if(cp==0&&ix==0)break; if(cp<=0)continue;
                if(ix>=0)source[ix]=cp;
            }
            int missing=0x25A1;
            var settings=Resolve("TMPro.TMP_Settings","Unity.TextMeshPro");
            if(settings!=null)
            {
                int configured=Int(settings.GetProperty("missingGlyphCharacter",Flags)?.GetValue(null,null));
                if(configured>0)missing=configured;
            }
            int end=0, supplementary=0, count=0; bool modern=Read(label,"m_TextProcessingArray") is Array;
            for(int i=0;i<n;i++)
            {
                object c=chars.GetValue(i);
                int ix=Int(Read(c,"index")),len=Int(Read(c,"stringLength"));
                if(ix<end||ix<0||ix>=raw.Length||len<1||len>2||ix+len>raw.Length)return false;
                // Any skipped characters must be exactly the game's size markup.
                if(ix>end&&!MarkupGap(raw,end,ix))return false;
                int original=char.IsHighSurrogate(raw[ix])&&ix+1<raw.Length&&char.IsLowSurrogate(raw[ix+1])?
                    char.ConvertToUtf32(raw[ix],raw[ix+1]):raw[ix];
                if(len!=(original>0xFFFF?2:1))return false;
                int glyph=Int(Read(Read(c,"textElement"),"unicode"));
                if(glyph<0 || !source.TryGetValue(ix,out int parsed))return false;
                if(parsed!=glyph && !(modern && parsed==original))return false;
                if(glyph!=original)
                {
                    if(glyph!=missing && glyph!=0x20)return false;
                    replaced++;
                }
                else if(original>0xFFFF)supplementary++;
                end=ix+len;count++;
            }
            // Full correspondence of the freshly generated source (aside from size tags);
            // do not accept an unrelated cell's old glyphs even if it happens to fit.
            return count>0&&MarkupGap(raw,end,raw.Length)&&(replaced>0||supplementary>0);
        }
        static bool MarkupGap(string raw,int start,int end)
        {
            if(start==end)return true;
            string gap=raw.Substring(start,end-start);
            return gap.Replace("<size=80%>","").Replace("</size>","").Length==0;
        }
        static float ScaleToFit(float w,float h,float aw,float ah)
        {
            if(!FinitePositive(w)||!FinitePositive(h)||!FinitePositive(aw)||!FinitePositive(ah))return float.NaN;
            return Math.Min(aw/w,ah/h)*0.97f;
        }
        static bool Fits(float w,float h,float aw,float ah)
        {
            if(!FinitePositive(w)||!FinitePositive(h)||!FinitePositive(aw)||!FinitePositive(ah))return false;
            return w<=aw+0.001f&&h<=ah+0.001f;
        }
        static bool MeasureVisible(object label,out float width,out float height)
        {
            width=height=float.NaN;
            object ti=Read(label,"textInfo");var a=Read(ti,"characterInfo") as Array;int n=Int(Read(ti,"characterCount"));
            if(a==null||n<=0)return false;
            float left=float.PositiveInfinity,right=float.NegativeInfinity,bottom=float.PositiveInfinity,top=float.NegativeInfinity;
            for(int i=0;i<Math.Min(Math.Min(n,a.Length),4096);i++)
            {
                object c=a.GetValue(i);if(!Bool(Read(c,"isVisible")))continue;
                var bl=Read(c,"bottomLeft");var tr=Read(c,"topRight");
                float x0=Float(Read(bl,"x")),x1=Float(Read(tr,"x")),y0=Float(Read(bl,"y")),y1=Float(Read(tr,"y"));
                if(float.IsNaN(x0)||float.IsNaN(x1)||float.IsNaN(y0)||float.IsNaN(y1))return false;
                left=Math.Min(left,Math.Min(x0,x1));right=Math.Max(right,Math.Max(x0,x1));
                bottom=Math.Min(bottom,Math.Min(y0,y1));top=Math.Max(top,Math.Max(y0,y1));
            }
            width=right-left;height=top-bottom;
            return FinitePositive(width)&&FinitePositive(height);
        }

        static bool MatchesPrefix(string actual,string expected)
        {
            if(string.IsNullOrEmpty(actual)||string.IsNullOrEmpty(expected))return false;
            // Ellipsis/truncation may legally show a prefix, but don't mistake unrelated
            // stale letters or a single common first character for a successful repair.
            actual=actual.TrimEnd('\u2026','.',' ','\u200B');
            if(actual.Length<Math.Min(2,expected.Length))return false;
            return expected.StartsWith(actual,StringComparison.Ordinal);
        }
        static string RemoveEmptySubtitle(string raw)
        {
            const string suffix=" <size=80%></size>";
            return raw!=null&&raw.EndsWith(suffix,StringComparison.Ordinal)?raw.Substring(0,raw.Length-suffix.Length):raw;
        }
        static string WithoutGameSizeMarkup(string raw)
        {return RemoveEmptySubtitle(raw).Replace(" <size=80%>"," ").Replace("</size>","");}

        void SaveSettings(Entry e)
        {
            if(e.Adjusted)return;
            e.BaseSize=Read(e.Label,"m_fontSizeBase");e.OldSize=Read(e.Label,"fontSize");
            e.OldAuto=Read(e.Label,"enableAutoSizing");e.OldOverflow=Read(e.Label,"overflowMode");e.OldWrap=Read(e.Label,"enableWordWrapping");
            e.Adjusted=true;
        }
        static void Restore(Entry e)
        {
            if(!e.Adjusted||!Alive(e.Label))return;
            object t=e.Label;
            if(e.OldAuto!=null)SetProperty(t,"enableAutoSizing",false);
            if(e.OldSize!=null)SetProperty(t,"fontSize",e.OldSize);
            if(e.BaseSize!=null)SetField(t,"m_fontSizeBase",e.BaseSize);
            if(e.OldAuto!=null)SetProperty(t,"enableAutoSizing",e.OldAuto);
            if(e.OldOverflow!=null)SetProperty(t,"overflowMode",e.OldOverflow);
            if(e.OldWrap!=null)SetProperty(t,"enableWordWrapping",e.OldWrap);
            e.Adjusted=false;
        }

        // Clear only the failed title's renderer and stale managed vertex arrays.
        // Do not Mesh.Clear(): that would remove the index buffers necessary for reuse.
        static void Erase(object label)
        {
            Invoke(label,"ClearMesh",Type.EmptyTypes);
            var infos=Read(Read(label,"textInfo"),"meshInfo") as Array;
            if(infos==null)return;
            foreach(object mi in infos)
            {
                var v=Read(mi,"vertices") as Array;
                if(v!=null&&v.Length<=65536)Array.Clear(v,0,v.Length);
            }
            // Use TMP's own upload to zero the native mesh, preserving topology.
            var flags=Resolve("TMPro.TMP_VertexDataUpdateFlags","Unity.TextMeshPro");
            if(flags!=null&&Enum.IsDefined(flags,"Vertices")) { try { Invoke(label,"UpdateVertexData",new[]{flags},Enum.Parse(flags,"Vertices")); } catch { /* Rendering is already detached; continue with fresh generation. */ } }
            Invoke(label,"ClearMesh",Type.EmptyTypes);
        }

        static int UsedVertices(object t)
        {
            var infos=Read(Read(t,"textInfo"),"meshInfo") as Array;
            int total=0;
            if(infos!=null)foreach(object m in infos){int n=Int(Read(m,"vertexCount"));if(n>0)total+=n;}
            return total;
        }
        static int Count(object t)=>Int(Read(Read(t,"textInfo"),"characterCount"));
        static int Visible(object t)
        {
            object ti=Read(t,"textInfo");var a=Read(ti,"characterInfo") as Array;int n=Int(Read(ti,"characterCount")),v=0;
            if(a!=null)for(int i=0;i<Math.Min(Math.Min(n,a.Length),4096);i++)if(Bool(Read(a.GetValue(i),"isVisible")))v++;
            return v;
        }
        static string Parsed(object t)
        {
            object ti=Read(t,"textInfo");var a=Read(ti,"characterInfo") as Array;int n=Int(Read(ti,"characterCount"));
            var sb=new StringBuilder();
            if(a!=null)for(int i=0;i<Math.Min(Math.Min(n,a.Length),4096);i++)
                if(Read(a.GetValue(i),"character") is char c && c!='\u0000')sb.Append(c);
            return sb.ToString();
        }

        static string Text(object label)=>Read(label,"text") as string??"";
        static object LevelId(object[] args)=>LevelMember(args,"levelID");
        static string ReadStringArg(object[] args,string n)=>LevelMember(args,n) as string;
        static object LevelMember(object[] args,string n)
        {
            if(args==null||args.Length==0||args[0]==null)return null;
            var a=args[0];var direct=Read(a,n);if(direct!=null)return direct;
            foreach(var it in a.GetType().GetInterfaces())
            {var p=it.GetProperty(n,Flags);if(p!=null)return p.GetValue(a,null);}
            return null;
        }
        static bool Alive(object o)
        {
            if(o==null)return false;
            Type unity=Find("UnityEngine.Object");
            var op=unity?.GetMethod("op_Implicit",Flags,null,new[]{unity},null);
            return op==null||Bool(op.Invoke(null,new[]{o}));
        }
        static bool Active(object t)=>Bool(Read(Read(t,"gameObject"),"activeInHierarchy"))&&Bool(Read(t,"enabled"));
        static bool Bool(object a)=>a is bool b&&b;
        static int Int(object a){try{return a==null?-1:Convert.ToInt32(a,CultureInfo.InvariantCulture);}catch{return -1;}}
        static float Float(object a){try{return a==null?float.NaN:Convert.ToSingle(a,CultureInfo.InvariantCulture);}catch{return float.NaN;}}
        static bool FinitePositive(float v)=>v>0&&!float.IsInfinity(v)&&!float.IsNaN(v);
        static string F(object a)=>Float(a).ToString("G6",CultureInfo.InvariantCulture);

        static Type Find(string n) {if(TypeCache.TryGetValue(n,out var found))return found;foreach(var a in AppDomain.CurrentDomain.GetAssemblies()){try{var t=a.GetType(n,false);if(t!=null){TypeCache[n]=t;return t;}}catch{}}return null;}
        static Type Resolve(string n,string a)=>Find(n)??Type.GetType(n+", "+a,false);
        static FieldInfo FindField(Type t,string n)
        {for(;t!=null;t=t.BaseType){var f=t.GetField(n,Flags|BindingFlags.DeclaredOnly);if(f!=null)return f;}return null;}
        static PropertyInfo FindProperty(Type t,string n)
        {for(;t!=null;t=t.BaseType){var p=t.GetProperty(n,Flags|BindingFlags.DeclaredOnly);if(p!=null&&p.GetIndexParameters().Length==0)return p;}return null;}
        static MethodInfo FindMethod(Type t,string n,Type[] types)
        {return t?.GetMethod(n,Flags,null,types,null);}
        static object Read(object o,string n)
        {
            if(o==null)return null;
            var type=o.GetType();
            if(!ReadCache.TryGetValue(type,out var map)){map=new Dictionary<string,MemberInfo>(StringComparer.Ordinal);ReadCache[type]=map;}
            if(!map.TryGetValue(n,out var member))
            {
                member=(MemberInfo)FindProperty(type,n)??FindField(type,n);
                map[n]=member;
            }
            if(member is PropertyInfo p)return p.GetValue(o,null);
            if(member is FieldInfo f)return f.GetValue(o);
            return null;
        }
        static void SetProperty(object o,string n,object v)
        {var p=FindProperty(o.GetType(),n)??throw new MissingMemberException(n);p.SetValue(o,v,null);}
        static void SetField(object o,string n,object v)
        {var f=FindField(o.GetType(),n)??throw new MissingFieldException(n);f.SetValue(o,v);}
        static void Invoke(object o,string n,Type[] types,params object[] args)
        {var m=FindMethod(o.GetType(),n,types)??throw new MissingMethodException(n);m.Invoke(o,args);}
        static string Error(Exception e)
        {
            var s=e.GetType().Name+":"+e.Message;
            if(e.InnerException!=null)s+=" -> "+e.InnerException.GetType().Name+":"+e.InnerException.Message;
            return s.Length>300?s.Substring(0,300):s;
        }
        static void Trace(Entry e,string s){if(e.Trace==null)e.Trace=new StringBuilder();if(e.Trace.Length>0)e.Trace.Append(" | ");e.Trace.Append(s);}
        void Say(string s){if(reports++<100)log?.Info("SONGROWFIX "+s);}
        void Fault(string op,Exception e){if(errors++<8)log?.Warn("SONGROWFIX "+op+" "+Error(e));}
    }
}
