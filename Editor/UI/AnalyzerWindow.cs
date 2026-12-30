using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using UnityEngine;
using UnityEditor;
using static Zxl.AssetAnalyzer.Lang;
using Object=UnityEngine.Object;

namespace Zxl.AssetAnalyzer
{
    internal enum View { Table, Grid, Folders, Tree, Nodes, Map, Stats, Compare }
    internal enum Page { Overview, Browser, Scope, Packs, History, Recovery, Setup }
    internal sealed partial class AnalyzerWindow : EditorWindow
    {
        Preferences prefs;
        Layout layout;
        Options Opt=>prefs.options;
        Index data;
        Scan scan;
        bool dirty, locked, detail=true, side=true, changeDuringScan;
        Page page;
        View view;
        string query="",folder="",error="",message="",setName="",pending;
        double refreshAt;
        Row selected,anchor;
        List<Row> result=new List<Row>();
        HashSet<string> chosen=new HashSet<string>();
        HashSet<string> subset;
        List<Row> SelectionRows=>data==null ? new List<Row>() : chosen.Where(data.ids.ContainsKey).Select(k=>data.ids[k]).ToList();
        Vector2 scroll,details,settingsScroll,folderScroll,mainScroll;
        long source,estimated;
        int missingEstimates;
        string summary="";
        readonly Color accent=new Color(.23f,.73f,.69f);
        static readonly Color amber=new Color(.96f,.69f,.23f);
        static GUIStyle headerStyle,smallStyle,wrapStyle;
        static GUIStyle Header=>headerStyle??(headerStyle=new GUIStyle(EditorStyles.boldLabel){fontSize=14});
        static GUIStyle Small=>smallStyle??(smallStyle=new GUIStyle(EditorStyles.miniLabel){wordWrap=true});
        static GUIStyle Wrap=>wrapStyle??(wrapStyle=new GUIStyle(EditorStyles.label){wordWrap=true});
        static readonly string[] PagesEn={"Overview","Browse","Coverage","Bundles","History","Recovery","Settings"};
        static readonly string[] PagesCn={"总览","资源浏览","分析覆盖","资源包","历史报告","隔离恢复","设置"};
        static Color Tint(Row r)=>r.Candidate?new Color(.95f,.46f,.35f):
            r.state==Usage.Unknown || r.state==Usage.Possible?amber:new Color(.28f,.76f,.67f);
        static void Label(string s)=>GUILayout.Label(s,Wrap);
        static bool B(string s,float width=0)=>width>0?GUILayout.Button(s,GUILayout.Width(width)):GUILayout.Button(s);
        static void Section(string s) { GUILayout.Space(8); GUILayout.Label(s,Header,GUILayout.Height(23)); }
        static void Item(GenericMenu menu,string key,Action action,bool on=false)
            =>menu.AddItem(new GUIContent(key),on,()=>Run(action));
        static void Run(Action action)
        {
            try {action();}
            catch(ExitGUIException){throw;}
            catch(Exception e) { Debug.LogException(e); EditorUtility.DisplayDialog("Asset Analyzer",e.GetBaseException().Message,"OK"); }
        }
        static bool Confirm(string title,string text)=>EditorUtility.DisplayDialog(title,text,L("继续","Continue"),L("取消","Cancel"));
        static AnalyzerWindow ShowTool()
        {
            var w=GetWindow<AnalyzerWindow>();
            w.minSize=new Vector2(950,540); w.titleContent=new GUIContent("Asset Analyzer"); w.Show(); return w;
        }
        [MenuItem("Tools/资源分析中心",false,102)]
        static void Open()=>ShowTool();
        [MenuItem("Assets/Asset Analyzer/Inspect selection",false,2000)]
        static void Inspect()
        {
            var w=ShowTool();
            w.pending=AssetDatabase.GetAssetPath(Selection.activeObject);
            if(w.data==null) w.StartScan(Depth.Deep,false);
            else w.UsePending();
        }
        [MenuItem("Assets/Asset Analyzer/Find references",false,2001)]
        static void References() { Inspect(); var w=ShowTool(); w.OpenTree(true); }
        void UsePending()
        {
            if(string.IsNullOrEmpty(pending) || data==null) return;
            ResetScope(); page=Page.Browser;
            if(data.paths.TryGetValue(pending,out var r)) { Select(r); query="guid:="+r.f.id; }
            else folder=pending;
            pending=null; Filter();
        }
        void OnEnable()
        {
            minSize=new Vector2(950,540); titleContent=new GUIContent("Asset Analyzer");
            try
            {
                prefs=Store.Read<Preferences>(Store.Config)??new Preferences();
                en=prefs.english;
                layout=string.IsNullOrEmpty(prefs.layout)?new Layout():JsonUtility.FromJson<Layout>(prefs.layout);
                query=prefs.query??"";
                data=Store.Load(prefs);
                if(data!=null) {dirty=true; ReferenceClasses.Classify(data,true); Filter();}
            }
            catch(Exception e) { prefs=prefs??new Preferences(); layout=layout??new Layout(); error=e.Message; }
            prefs.NormalizeDisplay();
            EditorApplication.update+=Pump;
            EditorApplication.projectChanged+=Changed;
        }
        void Save()
        {
            if(prefs==null || layout==null) return;
            prefs.layout=JsonUtility.ToJson(layout); prefs.query=query;
            Store.Write(Store.Config,prefs);
        }
        void OnDisable()
        {
            EditorApplication.update-=Pump;
            EditorApplication.projectChanged-=Changed;
            scan?.Dispose();scan=null;
            RefreshDisplay(); Save(); ReleaseSettings();
        }
        void MarkStale(bool lockCleanup=true)
        {
            if(lockCleanup) dirty=true;
            // Excluded folders can change again while the index is already stale.
            referencePanel=null;coverage=null;
            if(data==null || data.referenceCoverage==ReferenceCoverage.Stale) return;
            ReferenceClasses.Classify(data,true);
            overview=null;detailLines=null;comparison=null;groupCache=null;
            rowCache.Clear();
            // Invalidate cached results as well as cells, including saved strict queries.
            if(UsesReferenceFields(query) || layout.sorts.Any(s=>UsesReferenceFields(s.key))) Filter();
        }
        static bool UsesReferenceFields(string text)=>!string.IsNullOrEmpty(text) &&
            (text.IndexOf("strict",StringComparison.OrdinalIgnoreCase)>=0 ||
             text.IndexOf("category",StringComparison.OrdinalIgnoreCase)>=0 ||
             text.IndexOf("potential",StringComparison.OrdinalIgnoreCase)>=0);
        void Changed()
        {
            if(scan!=null) changeDuringScan=true;
            if(data!=null) MarkStale(Opt.watch);
            locations.Clear();
            RefreshDisplay();
            Repaint();
        }
        void StartScan(Depth depth,bool incremental)
        {
            if(scan!=null || EditorApplication.isPlayingOrWillChangePlaymode) return;
            Save(); error=message=""; changeDuringScan=false;
            scan=new Scan(prefs,depth,incremental?data:null); Repaint();
        }
        void Stop()
        {
            scan?.Dispose();scan=null;
        }
        void Pump()
        {
            PollReports();
            if(packRefreshAt>0 && EditorApplication.timeSinceStartup>=packRefreshAt)
            {
                packRefreshAt=0;packQuery=filterPack;packLines=null;
                if(page==Page.Packs){mainScroll=Vector2.zero;Repaint();}
            }
            if(refreshAt>0 && EditorApplication.timeSinceStartup>=refreshAt)
            { refreshAt=0; Filter(); Repaint(); }
            if(scan==null)
            {
                if(previews.Active && !EditorApplication.isCompiling && !EditorApplication.isUpdating && !EditorApplication.isPlayingOrWillChangePlaymode && previews.Tick(Display)) Repaint();
                return;
            }
            if(scan.paused) return;
            try
            {
                if(EditorApplication.isPlayingOrWillChangePlaymode) {Stop(); return;}
                if(!scan.Tick())
                {
                    var x=scan.result;
                    if(changeDuringScan)
                    {
                        x.Gap("Project changed during scan / 扫描过程中项目发生变化");
                        ReferenceClasses.Classify(x,true);
                    }
                    if(data!=null && x.removed.Count==0) Graph.Compare(x,data);
                    Store.Write(Store.Cache,x);
                    string id=selected?.f.id;
                    if(baseline!=null) Graph.Compare(x,baseline);
                    data=x; dirty=changeDuringScan; selected=null; anchor=null; subset=null;
                    chosen.Clear();locked=false;locations.Clear();summary="";
                    message=L("复用缓存 ","Reused ")+scan.reused+" / "+data.rows.Count;
                    Stop(); RefreshDisplay(); Filter();
                    if(id!=null && data.ids.TryGetValue(id,out var r)) Select(r);
                    UsePending();
                }
            }
            catch(Exception e) { Stop(); error=e.GetBaseException().Message; Debug.LogException(e); }
            Repaint();
        }
        void ResetScope()
        {
            folder=""; query=""; subset=null; page=Page.Browser; view=View.Table;
        }
        void Locate(Row r)
        {
            var obj=AssetDatabase.LoadMainAssetAtPath(r.Path);
            if(obj) {Selection.activeObject=obj; EditorGUIUtility.PingObject(obj);}
        }
        void Select(Row r)
        {
            selected=r; details=Vector2.zero; ResetNavigation();
            detailLines=null; locations.Clear(); Repaint();
        }
        void Mark(Row r)
        {
            rowCache.Remove(r);
            if(r==selected && fieldsOpen) detailLines=null;
            if(!prefs.marks.Contains(r.mark)) prefs.marks.Add(r.mark);
        }
        void Filter()
        {
            if(data==null) return;
            refreshAt=0;pageCheckDirty=true;headers.Clear();
            try
            {
                error="";
                var q=new Query(query);
                if(q.order.Count>0) layout.sorts=q.order;
                if(layout.sorts.Count==0) layout.sorts.Add(new Sort("name",false));
                var excludes=Text.Split(Opt.exclude);
                var rows=new List<Row>(data.rows.Count);
                foreach(var r in data.rows)
                {
                    if((subset!=null && !subset.Contains(r.f.id)) || (folder!="" && !Text.At(r.Path,folder))) continue;
                    bool hidden=false;
                    foreach(var path in excludes) if(Text.At(r.Path,path)) {hidden=true;break;}
                    if(!hidden && q.match(r)) rows.Add(r);
                }
                layout.Apply(rows);
                if(q.top>0) rows=rows.Take(q.top).ToList();
                result=rows;
                source=rows.Sum(r=>r.f.size); estimated=Graph.Sum(rows,r=>r.f.memory); missingEstimates=rows.Count(r=>r.f.memory<0);
                UpdateTotalLabel();
                scroll=Vector2.zero; mainScroll=Vector2.zero; pageNumber=0; groupCache=null;
            }
            catch(Exception e) { error=e.Message; result.Clear(); pageNumber=0; source=0; estimated=-1; missingEstimates=0; groupCache=null; UpdateTotalLabel(); }
        }
        void Recount()
        {
            pageCheckDirty=true;comparison=null;
            var set=SelectionRows;
            if(set.Count==0) {summary="";return;}
            var all=Graph.Walk(set);
            string Mem(IEnumerable<Row> list)=> (list.Any(r=>r.f.memory<0)?"≥ ":"")+Text.Bytes(Graph.Sum(list,r=>r.f.memory));
            summary=L("选中 ","Selected ")+set.Count+"  ·  "+Text.Bytes(set.Sum(r=>r.f.size))+
                L("   预估 ","   Est. ")+Mem(set)+L("   含依赖 ","   With deps ")+Mem(all)+L("   包内 ","   Packed ")+Text.Bytes(Graph.Sum(set,r=>r.packed));
        }

        void OnGUI()
        {
            if(prefs==null) return;
            en=prefs.english;
            bool painting=Painting;
            if(painting) previews.BeginPaint();
            if(Event.current.rawType==EventType.ScrollWheel || Event.current.rawType==EventType.MouseDrag) previews.Scrolling();
            Drag();
            Top();
            if(!string.IsNullOrEmpty(error)) EditorGUILayout.HelpBox(error,MessageType.Error);
            if(scan!=null)
            {
                EditorGUILayout.BeginHorizontal();
                EditorGUI.ProgressBar(GUILayoutUtility.GetRect(20,20,GUILayout.ExpandWidth(true)),scan.progress,scan.phase+"   "+scan.progress.ToString("P0"));
                if(B(scan.paused?L("继续","Resume"):L("暂停","Pause"),76)) scan.paused=!scan.paused;
                if(B(L("取消","Cancel"),64)) Stop();
                EditorGUILayout.EndHorizontal();
            }
            if(data!=null && (dirty || data.limited || data.referenceCoverage!=ReferenceCoverage.Ready) && page!=Page.Setup)
            {
                EditorGUILayout.BeginHorizontal(EditorStyles.helpBox);
                GUILayout.Label(dirty?L("缓存或配置待刷新。清理已锁定。","Refresh cached data before editing."):
                    data.limited?L("覆盖不完整，已锁定清理。","Partial coverage. Cleanup locked.")+" "+data.gaps.FirstOrDefault():
                    L("完全无引用暂不可判定。","Strict results unavailable. ")+ReferenceClasses.CoverageText(data.referenceCoverage),EditorStyles.miniLabel);
                if(B(L("查看覆盖","Coverage"),100)) page=Page.Scope;
                EditorGUILayout.EndHorizontal();
            }
            using(new EditorGUI.DisabledScope(scan!=null))
            {
                if(page==Page.Setup) Settings();
                else if(page==Page.Recovery) Recovery();
                else if(page==Page.History) History();
                else if(data==null) Welcome();
                else if(page==Page.Browser) Browser();
                else if(page==Page.Overview) Overview();
                else if(page==Page.Scope) Coverage();
                else Packs();
            }
            if(painting) previews.FinishPaint();
        }

        void Top()
        {
            EditorGUILayout.BeginHorizontal(EditorStyles.toolbar);
            GUILayout.Label("  ASSET ANALYZER",EditorStyles.boldLabel,GUILayout.Width(128));
            int i=GUILayout.Toolbar((int)page,en?PagesEn:PagesCn,EditorStyles.toolbarButton,GUILayout.Width(Mathf.Min(630,position.width-442)));
            if(i!=(int)page) {page=(Page)i; mainScroll=Vector2.zero; previews.BeginPaint(); ResetReports();recoveryLines=null;archive=null;}
            GUILayout.FlexibleSpace();
            if(GUILayout.Button(L("使用说明","Help"),EditorStyles.toolbarButton,GUILayout.Width(72)))
                GuideWindow.Open(GuideBook.Context(page,view,tab,data!=null,scan!=null,editing,metric,query),en);
            if(GUILayout.Button(en?"中文":"EN",EditorStyles.toolbarButton,GUILayout.Width(42))) {prefs.english=!en; en=prefs.english; RefreshDisplay(); UpdateTotalLabel(); Recount();}
            using(new EditorGUI.DisabledScope(scan!=null || EditorApplication.isPlayingOrWillChangePlaymode))
            {
                if(GUILayout.Button(L("深度扫描","Deep scan"),EditorStyles.toolbarButton,GUILayout.Width(84))) StartScan(Depth.Deep,false);
                if(GUILayout.Button(L("增量","Update"),EditorStyles.toolbarButton,GUILayout.Width(65))) StartScan(Depth.Deep,true);
                if(GUILayout.Button("▼",EditorStyles.toolbarDropDown,GUILayout.Width(27)))
                {
                    var m=new GenericMenu();
                    Item(m,L("快速扫描","Quick"),()=>StartScan(Depth.Quick,false));
                    Item(m,L("全面扫描","Full"),()=>StartScan(Depth.Full,false));
                    Item(m,L("深度扫描","Deep"),()=>StartScan(Depth.Deep,false));
                    Item(m,L("扫描并查看选中目录","Scan and show selection"),Inspect);
                    m.ShowAsContext();
                }
            }
            EditorGUILayout.EndHorizontal();
        }
        void Welcome()
        {
            GUILayout.FlexibleSpace();
            EditorGUILayout.BeginHorizontal();GUILayout.FlexibleSpace();EditorGUILayout.BeginVertical(GUILayout.Width(580));
            GUILayout.Label(L("从项目入口追踪每一份资源","Trace assets from project entry points"),new GUIStyle(Header){fontSize=22},GUILayout.Height(39));
            Label(L("深度扫描会建立引用索引，分析动态路径、重复文件和内存。首次扫描可能花费几分钟。可随时暂停或取消。","Deep scan indexes dependencies, runtime paths, duplicates and memory. Pause or cancel at any time."));
            GUILayout.Space(16);
            if(modules==null) modules=Modules.Detect(Opt);
            foreach(var m in modules) Label(m.name+"    "+m.version+"    "+m.mode);
            GUILayout.Space(18);
            EditorGUILayout.BeginHorizontal();
            if(B(L("配置扫描","Configure"))) page=Page.Setup;
            using(new EditorGUI.DisabledScope(EditorApplication.isPlayingOrWillChangePlaymode))
                if(B(L("开始深度扫描","Start deep scan"))) StartScan(Depth.Deep,false);
            EditorGUILayout.EndHorizontal();
            EditorGUILayout.EndVertical();GUILayout.FlexibleSpace();EditorGUILayout.EndHorizontal(); GUILayout.FlexibleSpace();
        }
        void Drag()
        {
            var e=Event.current;
            if(scan!=null || (e.type!=EventType.DragUpdated && e.type!=EventType.DragPerform)) return;
            var paths=DragAndDrop.paths.Where(p=>p.StartsWith("Assets/")).ToArray();
            if(paths.Length==0) return;
            DragAndDrop.visualMode=DragAndDropVisualMode.Link;
            if(e.type==EventType.DragPerform)
            {
                DragAndDrop.AcceptDrag();
                if(data==null) { pending=paths[0]; StartScan(Depth.Deep,false); }
                else
                {
                    ResetScope(); Narrow(data.rows.Where(r=>paths.Any(p=>Text.At(r.Path,p))));
                    if(result.Count>0) Select(result[0]);
                }
            }
            e.Use();
        }
        void Narrow(IEnumerable<Row> rows)
        {
            var ids=rows.Select(r=>r.f.id).ToArray();
            ResetScope(); subset=new HashSet<string>(ids); Filter();
        }
        void ShowQuery(string s) {ResetScope();query=s;Filter();}
    }
}
