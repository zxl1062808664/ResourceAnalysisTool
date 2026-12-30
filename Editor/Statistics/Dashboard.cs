using System;
using System.Linq;
using System.IO;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using static Zxl.AssetAnalyzer.Lang;

namespace Zxl.AssetAnalyzer
{
    internal sealed partial class AnalyzerWindow
    {
        sealed class Bucket
        {
            internal string label;
            internal GUIContent caption,value,mapLabel;
            internal float fraction;
            internal List<Row> members;
            internal long size,mem,gpu,packed,unused,depMem,potential;
            internal int count,unknown;
            internal double Metric(int i)
            {
                switch(i)
                {
                    case 1:return mem;case 2:return gpu;case 3:return packed;case 4:return unused;case 5:return members.Count;
                    case 6:return count;case 7:return (double)count/members.Count;case 8:return depMem;
                    case 9:return potential;default:return size;
                }
            }
        }
        List<Bucket> groupCache;
        int grouping,metric,depth=1,groupSort=-1;
        bool asc;
        View groupedView;
        static readonly string[] MetricsEn={"File","Est. RAM","GPU","Packed","Unused bytes","Count","Unused","Ratio","Deps RAM","Potential"};
        static readonly string[] MetricsCn={"文件体积","预估内存","预估显存","打包体积","候选体积","文件数","候选数","候选比例","含依赖内存","理论可释放"};
        static readonly string[] GroupEn={"Folder","Type","Usage","Extension","Package","Scope","Island","Duplicate","Asset","Ref. class"};
        static readonly string[] GroupCn={"目录","类型","状态","扩展名","包名","地区/平台","孤立组","重复组","单个资源","引用分类"};
        bool sortGroups;
        List<Bucket> mapItems;
        double mapTotal;
        Rect mapArea;
        readonly List<(Rect rect,Bucket bucket,Color color)> tiles=new List<(Rect,Bucket,Color)>();
        readonly List<(Rect rect,Bucket bucket)> tileLabels=new List<(Rect,Bucket)>();
        GUIStyle tileStyle;
        readonly GUIContent tileHint=new GUIContent();
        Texture2D mapTexture;
        void ReleaseMap()
        {
            if(mapTexture) DestroyImmediate(mapTexture);
            mapTexture=null;mapItems=null;mapArea=default;tiles.Clear();tileLabels.Clear();
        }
        string FormatMetric(double n)=>n<0?"—":metric==7?n.ToString("P1"):metric==5||metric==6?n.ToString("0"):Text.Bytes((long)n);
        void Groups()
        {
            if(groupCache!=null && groupedView==view)
            {
                if(sortGroups) SortGroups();
                return;
            }
            ReleaseMap();
            int levels=folder==""?1:folder.Split('/').Length;
            groupedView=view;
            string Key(Row row)
            {
                if(view!=View.Folders)
                    switch(grouping)
                    {
                        case 1:return row.f.type;
                        case 2:return Lang.State(row.state);
                        case 3:return row.f.Ext;
                        case 4:return row.package??"—";
                        case 5:return string.Join(",",row.scopes);
                        case 6:return row.island>0?"#"+row.island:"—";
                        case 7:return row.Duplicate?row.f.hash:"—";
                        case 8:return row.Path;
                        case 9:return ReferenceClasses.Label(row.category);
                    }
                string dir=row.f.Dir;
                int index=-1;
                for(int i=0;i<levels+depth;i++) if((index=dir.IndexOf('/',index+1))<0) return dir;
                return dir.Substring(0,index);
            }
            groupCache=result.GroupBy(Key).Select(g=>{
                var set=g.ToList();
                return new Bucket {label=g.Key,members=set,size=set.Sum(r=>r.f.size),mem=Graph.Sum(set,r=>r.f.memory),
                    unknown=set.Count(r=>r.f.memory<0),gpu=Graph.Sum(set,r=>r.f.gpu),packed=Graph.Sum(set,r=>r.packed),
                    potential=metric==9?Graph.Sum(set,r=>r.potential):-1,
                    unused=set.Where(r=>r.Candidate).Sum(r=>r.f.size),count=set.Count(r=>r.Candidate),
                    depMem=metric!=8?-1:set.Count==1?set[0].depMemory:Graph.Sum(Graph.Walk(set),r=>r.f.memory)};
            }).ToList();
            double max=groupCache.Count==0?0:groupCache.Max(b=>b.Metric(metric));
            foreach(var b in groupCache)
            {
                double v=b.Metric(metric);
                b.fraction=max>0 && v>0?(float)(v/max):0;
                string label=(string.IsNullOrEmpty(b.label)?"—":b.label)+"  ·  "+b.members.Count;
                if(view==View.Folders) label+="\n"+Text.Bytes(b.size)+"  ·  "+L("候选 ","Candidates ")+b.count+" / "+b.Metric(7).ToString("P1")+"   ·   "+L("内存未知 ","Unknown ")+b.unknown;
                b.caption=new GUIContent(label,label);
                b.value=new GUIContent(FormatMetric(v));
            }
            SortGroups();
        }
        void SortGroups()
        {
            sortGroups=false;
            if(groupSort==0) groupCache=groupCache.OrderBy(b=>b.label).ToList();
            else groupCache=groupCache.OrderBy(b=>b.Metric(metric)<0).ThenBy(b=>b.Metric(metric)*(asc?1:-1)).ToList();
            if(view!=View.Map) return;
            mapItems=groupCache.Where(b=>b.Metric(metric)>0).OrderByDescending(b=>b.Metric(metric)).ToList();
            mapTotal=mapItems.Sum(b=>b.Metric(metric));
            mapArea=default;
        }
        void Drill(Bucket b)
        {
            if(b.members.Count==1) {Select(b.members[0]);detail=true;}
            else if((grouping==0 || view==View.Folders) && folder!=b.label) {folder=b.label;Filter();}
            else Narrow(b.members);
        }
        void Statistics()
        {
            EditorGUILayout.BeginHorizontal();
            EditorGUI.BeginChangeCheck();
            if(view!=View.Folders)
                grouping=EditorGUILayout.Popup(grouping,en?GroupEn:GroupCn,GUILayout.Width(96));
            if(view==View.Folders || grouping==0) depth=EditorGUILayout.IntSlider(depth,1,10,GUILayout.MaxWidth(112));
            metric=EditorGUILayout.Popup(metric,en?MetricsEn:MetricsCn,GUILayout.Width(110));
            if(EditorGUI.EndChangeCheck()) {groupCache=null;groupSort=-1;}
            if(B(asc?"↑":"↓",27)) {asc=!asc;sortGroups=true;}
            if(B("A–Z",46)) {groupSort=groupSort==0?-1:0;sortGroups=true;}
            if(B("↰",30)) {folder=folder==""?"":Path.GetDirectoryName(folder)?.Replace('\\','/')??"";Filter();}
            EditorGUILayout.EndHorizontal();
            var area=Viewport();
            if(SkipViewport) return;
            Groups();
            if(view==View.Map) {DrawMap(area);return;}
            float stride=view==View.Folders?45:31,w=ContentWidth(area);
            var slice=StartRows(area,ref mainScroll,groupCache.Count,stride);
            Bucket clicked=null;
            for(int i=slice.first;i<slice.end;i++)
            {
                var b=groupCache[i];
                var r=new Rect(0,i*stride,w,stride-2);
                if(Painting)
                {
                    EditorGUI.DrawRect(r,new Color(.32f,.42f,.5f,.12f));
                    if(b.fraction>0) EditorGUI.DrawRect(new Rect(0,r.y,b.fraction*w,r.height),new Color(.15f,.65f,.62f,.32f));
                    GUI.Label(new Rect(w-108,r.y,105,r.height),b.value,EditorStyles.boldLabel);
                }
                if(GUI.Button(new Rect(4,r.y,Mathf.Max(1,w-112),r.height),b.caption,EditorStyles.label)) clicked=b;
            }
            GUI.EndScrollView();
            if(clicked!=null) Drill(clicked);
        }
        void DrawMap(Rect area)
        {
            if(mapItems.Count==0) {GUI.Label(area,L("该指标无正值数据","No positive values"));return;}
            var e=Event.current;
            if(!Painting && e.type!=EventType.MouseDown) return;
            if(split!=0 && mapTexture)
            {
                if(Painting) GUI.DrawTexture(area,mapTexture);
                return;
            }
            if(area!=mapArea)
            {
                mapArea=area;tiles.Clear();tileLabels.Clear();
                Map(area,mapItems,0,mapItems.Count,mapTotal);
                if(tiles.Count>256) BakeMap();
                else if(mapTexture) {DestroyImmediate(mapTexture);mapTexture=null;}
            }
            if(Painting)
            {
                if(mapTexture) GUI.DrawTexture(area,mapTexture);
                else foreach(var tile in tiles)
                    EditorGUI.DrawRect(new Rect(tile.rect.x,tile.rect.y,tile.rect.width-1,tile.rect.height-1),tile.color);
                if(tileStyle==null) tileStyle=new GUIStyle(EditorStyles.whiteLabel){alignment=TextAnchor.MiddleCenter,wordWrap=true,clipping=TextClipping.Clip};
                foreach(var t in tileLabels) GUI.Label(t.rect,t.bucket.mapLabel,tileStyle);
            }
            if(!area.Contains(e.mousePosition)) return;
            foreach(var t in tiles)
            {
                if(!t.rect.Contains(e.mousePosition)) continue;
                if(Painting && (t.rect.width<52 || t.rect.height<33))
                {
                    tileHint.tooltip=t.bucket.mapLabel.tooltip;
                    GUI.Label(t.rect,tileHint,GUIStyle.none);
                }
                if(GUI.enabled && e.type==EventType.MouseDown && e.button==0) {e.Use();Drill(t.bucket);}
                break;
            }
        }
        // Dense maps use one owned background texture. Labels and hit targets retain full GUI precision.
        void BakeMap()
        {
            float scale=Mathf.Min(1,1536/Mathf.Max(mapArea.width,mapArea.height));
            int w=Mathf.Max(1,Mathf.RoundToInt(mapArea.width*scale)),h=Mathf.Max(1,Mathf.RoundToInt(mapArea.height*scale));
            if(mapTexture) DestroyImmediate(mapTexture);
            mapTexture=new Texture2D(w,h,TextureFormat.RGBA32,false){hideFlags=HideFlags.HideAndDontSave,filterMode=FilterMode.Point};
            var pixels=new Color32[w*h];
            foreach(var t in tiles)
            {
                int x0=Mathf.Clamp(Mathf.RoundToInt((t.rect.x-mapArea.x)*scale),0,w);
                int x1=Mathf.Clamp(Mathf.RoundToInt((t.rect.xMax-mapArea.x)*scale),0,w);
                int y0=Mathf.Clamp(Mathf.RoundToInt((t.rect.y-mapArea.y)*scale),0,h);
                int y1=Mathf.Clamp(Mathf.RoundToInt((t.rect.yMax-mapArea.y)*scale),0,h);
                if(x1-x0>2) --x1;
                if(y1-y0>2) --y1;
                Color32 color=t.color;
                for(int y=y0;y<y1;y++)
                {
                    int offset=(h-y-1)*w;
                    for(int x=x0;x<x1;x++) pixels[offset+x]=color;
                }
            }
            mapTexture.SetPixels32(pixels);
            mapTexture.Apply(false,true);
        }
        void Map(Rect rect,List<Bucket> groups,int start,int end,double sum)
        {
            if(rect.width<2 || rect.height<2) return;
            if(end-start==1)
            {
                var b=groups[start];
                var color=Color.HSVToRGB(.45f+(start%8)*.026f,.54f,.45f+(start%4)*.07f);
                if(b.mapLabel==null)
                {
                    string label=b.label+"\n"+b.value.text;
                    b.mapLabel=new GUIContent(label,label);
                }
                tiles.Add((rect,b,color));
                if(rect.width>=52 && rect.height>=33) tileLabels.Add((rect,b));
                return;
            }
            int cut=start; double left=0;
            do {left+=groups[cut++].Metric(metric);} while(cut<end-1 && left<sum*.48);
            Rect a=rect,b2=rect;
            if(rect.width>=rect.height) {a.width=(float)(rect.width*left/sum);b2.xMin=a.xMax;}
            else {a.height=(float)(rect.height*left/sum);b2.yMin=a.yMax;}
            Map(a,groups,start,cut,left);Map(b2,groups,cut,end,sum-left);
        }

        sealed class OverviewData
        {
            internal readonly List<(string title,string count,string size,string query)> cards=new List<(string,string,string,string)>();
            internal readonly List<(List<Row> rows,GUIContent text,float ratio)> bars=new List<(List<Row>,GUIContent,float)>();
            internal string summary;
        }
        sealed class ReferencePanel
        {
            internal readonly List<(string id,GUIContent button,string summary)> groups=new List<(string,GUIContent,string)>();
            internal readonly string[] metrics=new string[4];
            internal readonly string note;
            internal readonly bool available;
            internal ReferencePanel(Index index,string exclude)
            {
                var totals=ReferenceClasses.All.ToDictionary(id=>id,id=>new ReferenceTotals());
                var hidden=Text.Split(exclude);
                // Use the same visible scope as ShowQuery. Zero owners is an overlapping filter.
                foreach(var r in index.rows)
                {
                    bool skip=false;
                    foreach(var path in hidden) if(Text.At(r.Path,path)) {skip=true;break;}
                    if(skip) continue;
                    if(r.category!=ReferenceClasses.Zero) totals[r.category].Add(r);
                    if(r.prev.Count==0) totals[ReferenceClasses.Zero].Add(r);
                }
                available=index.referenceCoverage==ReferenceCoverage.Ready;
                note=ReferenceClasses.CoverageText(index.referenceCoverage);
                var strict=totals[ReferenceClasses.Strict];
                metrics[0]=available?strict.count.ToString("N0"):"—";
                metrics[1]=available?Text.Bytes(strict.bytes):"—";
                metrics[2]=available?strict.Memory:"—";
                metrics[3]=available?Text.Bytes(strict.potential):"—";
                foreach(var id in ReferenceClasses.All)
                {
                    var t=totals[id];
                    string label=ReferenceClasses.Label(id);
                    string count=id==ReferenceClasses.Strict && !available?"—":t.count.ToString("N0");
                    string title=label+"   "+count;
                    string summary=title+"   ·   "+L("源文件 ","Files ")+Text.Bytes(t.bytes)+
                        "   ·   "+L("预估内存 ","Est. RAM ")+t.Memory;
                    if(id==ReferenceClasses.Strict && !available) summary=title+"   ·   "+note;
                    if(id==ReferenceClasses.Zero) summary+=L("   ·   含其他分类中直接来源为 0 的文件","   ·   Includes zero-owner files in other classes");
                    groups.Add((id,new GUIContent(title,summary),summary));
                }
            }
        }
        ReferencePanel referencePanel;
        ReferencePanel ReferenceSummary=>referencePanel??(referencePanel=new ReferencePanel(data,Opt.exclude));
        static readonly string[] ReferenceTitlesCn={"资源数量","源文件体积","预估内存","理论可释放"};
        static readonly string[] ReferenceTitlesEn={"Files","Source size","Est. RAM","Potential"};
        void ReferenceOverview()
        {
            var panel=ReferenceSummary;
            EditorGUILayout.BeginVertical(EditorStyles.helpBox);
            EditorGUILayout.BeginHorizontal();
            EditorGUILayout.BeginVertical(GUILayout.Width(182));
            GUILayout.Label(L("完全无引用 · 扫描范围内","Unreferenced in scan"),Header);
            EditorGUILayout.BeginHorizontal();
            using(new EditorGUI.DisabledScope(!panel.available))
            {
                if(B(L("查看全部","View all"),84)) ShowQuery(ReferenceClasses.Filter(ReferenceClasses.Strict));
                if(B(L("仅看图片","Textures"),88)) ShowQuery(ReferenceClasses.Textures);
            }
            EditorGUILayout.EndHorizontal();
            EditorGUILayout.EndVertical();
            string[] titles=en?ReferenceTitlesEn:ReferenceTitlesCn;
            for(int i=0;i<titles.Length;i++)
            {
                EditorGUILayout.BeginVertical(GUILayout.ExpandWidth(true));
                GUILayout.Label(titles[i],EditorStyles.miniLabel);
                GUILayout.Label(panel.metrics[i],Header,GUILayout.Height(22));
                EditorGUILayout.EndVertical();
            }
            if(!panel.available && B(L("查看原因","Why?"),90)) {page=Page.Scope;mainScroll=Vector2.zero;}
            EditorGUILayout.EndHorizontal();
            GUILayout.Label(panel.note,Small);
            for(int i=1;i<panel.groups.Count;i++)
            {
                if((i-1)%4==0) EditorGUILayout.BeginHorizontal();
                var entry=panel.groups[i];
                if(GUILayout.Button(entry.button,GUILayout.ExpandWidth(true))) ShowQuery(ReferenceClasses.Filter(entry.id));
                if(i%4==0 || i==panel.groups.Count-1) EditorGUILayout.EndHorizontal();
            }
            EditorGUILayout.EndVertical();
        }
        OverviewData overview;
        GUIStyle cardStyle;
        OverviewData BuildOverview()
        {
            var pageData=new OverviewData();
            var rows=data.rows;
            void Card(string title,IEnumerable<Row> set,string q)
            {
                int count=0;long size=0;
                foreach(var r in set){count++;size+=r.f.size;}
                pageData.cards.Add((title,count.ToString("N0"),Text.Bytes(size)+"   ↗",q));
            }
            Card(L("全部","All"),rows,"");
            Card(L("可达与已观察","Reachable"),rows.Where(r=>(int)r.state>=(int)Usage.Dynamic && r.state!=Usage.Protected),"status:Root OR status:Indirect OR status:Dynamic OR status:Loaded OR status:Observed");
            Card(L("疑似未使用","Candidates"),rows.Where(r=>r.Candidate),"unused:true");
            Card(L("重复组成员","Duplicates"),rows.Where(r=>r.Duplicate),"duplicate:true sort:-waste");
            Card(L("缺失引用","Missing"),rows.Where(r=>r.missing>0),"missing:>0");
            Card(L("待复核","Review"),rows.Where(r=>r.state==Usage.Possible || r.state==Usage.Unknown),"status:Possible OR status:Unknown");
            long waste=rows.Where(a=>a.Duplicate).GroupBy(r=>r.f.hash).Sum(g=>g.First().f.size*(g.Count()-1));
            pageData.summary=L("重复文件理论冗余 ","Potential duplicate bytes ")+Text.Bytes(waste)+
                L("   ·   已知预估内存 ","   ·   Known estimates ")+Text.Bytes(Graph.Sum(rows,r=>r.f.memory))+
                L("   ·   未估算 ","   ·   Unknown ")+rows.Count(a=>a.f.memory<0)+
                L("   ·   孤立组 ","   ·   Orphans ")+rows.Select(a=>a.island).Distinct().Count(i=>i>0);
            double total=Math.Max(1,rows.Sum(r=>r.f.size));
            foreach(var g in rows.GroupBy(r=>r.f.type).Select(g=>new{g,size=g.Sum(r=>r.f.size)}).OrderByDescending(x=>x.size).Take(15))
            {
                string label="   "+g.g.Key+"    "+g.g.Count()+"   ·   "+Text.Bytes(g.size)+"   ·   "+(g.size/total).ToString("P1");
                pageData.bars.Add((g.g.ToList(),new GUIContent(label),(float)(g.size/total)));
            }
            return pageData;
        }
        void Overview()
        {
            if(overview==null) overview=BuildOverview();
            if(cardStyle==null) cardStyle=new GUIStyle(Header){fontSize=21};
            Section(L("项目资源概览","Project overview")+"    ·    "+data.target+"    "+data.mode);
            GUILayout.Label(data.date+"    "+message,Small);
            EditorGUILayout.BeginHorizontal();
            foreach(var c in overview.cards)
            {
                EditorGUILayout.BeginVertical(EditorStyles.helpBox,GUILayout.MinWidth(128));
                GUILayout.Label(c.title,EditorStyles.miniLabel);
                GUILayout.Label(c.count,cardStyle,GUILayout.Height(29));
                if(B(c.size)) ShowQuery(c.query);
                EditorGUILayout.EndVertical();
            }
            EditorGUILayout.EndHorizontal();
            EditorGUILayout.HelpBox(overview.summary,MessageType.Info);
            ReferenceOverview();
            EditorGUILayout.BeginHorizontal();
            if(B(L("目录体积","Folders"))) {ShowQuery("");view=View.Folders;}
            if(B(L("内存矩形图","Memory map"))) {ShowQuery("");grouping=0;metric=1;view=View.Map;}
            if(B(L("孤立组","Islands"))) {ShowQuery("unused:true");grouping=6;metric=0;view=View.Stats;}
            if(B(L("重复组","Duplicate sets"))) {ShowQuery("duplicate:true");grouping=7;metric=0;view=View.Stats;}
            if(B(L("最大文件 Top 100","Largest 100"))) ShowQuery("sort:-size top:100");
            if(B(L("导出全部","Export"))) ExportMenu();
            EditorGUILayout.EndHorizontal();
            Section(L("按类型统计源文件体积","Source bytes by type"));
            var area=Viewport();
            if(SkipViewport) return;
            var slice=StartRows(area,ref mainScroll,overview.bars.Count,29);
            for(int i=slice.first;i<slice.end;i++)
            {
                var b=overview.bars[i];
                var rc=new Rect(0,i*29,ContentWidth(area),27);
                if(Painting)
                {
                    EditorGUI.DrawRect(rc,new Color(.3f,.4f,.5f,.1f));
                    EditorGUI.DrawRect(new Rect(rc.x,rc.y,rc.width*b.ratio,rc.height),new Color(.15f,.65f,.6f,.43f));
                }
                if(GUI.Button(rc,b.text,EditorStyles.label)) Narrow(b.rows);
            }
            GUI.EndScrollView();
        }
        Lines packLines,coverage;
        List<(BundleData bundle,long shared,string text)> bundleSummary;
        int packSort;
        string filterPack="",packQuery="";
        double packRefreshAt;
        static readonly string[] PackEn={"Bytes","Count","Dependencies","Shared","Name"},PackCn={"包体积","资源数","依赖包数","重复文件体积","包名"};
        Lines BuildPacks()
        {
            if(bundleSummary==null)
            {
                bundleSummary=new List<(BundleData,long,string)>();
                foreach(var b in data.bundles)
                {
                    if(b.name==null) continue;
                    long shared=b.assets.Distinct().Where(p=>data.paths.TryGetValue(p,out var r) && r.bundles.Count>1).Sum(p=>data.paths[p].f.size);
                    string text=b.name+" · "+Text.Bytes(b.bytes)+" · "+b.assets.Count+"  ↗\n"+b.source+
                        L("    重复源文件 ","    Shared files ")+Text.Bytes(shared)+"    → "+string.Join(", ",b.dependencies);
                    bundleSummary.Add((b,shared,text));
                }
            }
            var lines=new Lines();
            var list=bundleSummary.Where(t=>t.bundle.name.IndexOf(packQuery,StringComparison.OrdinalIgnoreCase)>=0);
            foreach(var item in list.OrderByDescending(t=>packSort==0?t.bundle.bytes:packSort==1?t.bundle.assets.Count:
                packSort==2?t.bundle.dependencies.Count:packSort==3?t.shared:0).ThenBy(t=>t.bundle.name))
            {
                var b=item.bundle;
                lines.Add(item.text,()=>Narrow(b.assets.Where(data.paths.ContainsKey).Select(s=>data.paths[s])));
            }
            return lines;
        }
        void Packs()
        {
            Section(L("资源包与共享依赖","Bundles and shared dependencies"));
            EditorGUILayout.BeginHorizontal();
            string next=EditorGUILayout.TextField(filterPack,EditorStyles.toolbarSearchField);
            if(next!=filterPack) {filterPack=next;packRefreshAt=EditorApplication.timeSinceStartup+.18;}
            int sort=EditorGUILayout.Popup(packSort,en?PackEn:PackCn,GUILayout.Width(140));
            if(packSort!=sort) {packSort=sort;packLines=null;mainScroll=Vector2.zero;}
            if(B(L("查看跨包资源","Multi-bundle"))) Narrow(data.rows.Where(a=>a.bundles.Count>1));
            EditorGUILayout.EndHorizontal();
            Label(L("优先展示最近导入的构建报告。没有报告时显示规则推导的分包。","Latest imported build, otherwise estimated grouping by rules."));
            if(packLines==null) packLines=BuildPacks();
            packLines.Draw(ref mainScroll,Display.overscan);
        }
        string scopeA="",scopeB="";
        string[] scopeLabels;
        Lines BuildCoverage()
        {
            var lines=new Lines();
            var panel=ReferenceSummary;
            lines.Heading(L("引用分类 · 可见范围","Reference classes · visible files"));
            if(data.referenceCoverage==ReferenceCoverage.Skipped)
            {
                lines.Add(L("查看未完整读取的资源","Show incompletely inspected assets"),()=>ShowQuery("incomplete:true sort:-size"),warning:true);
                foreach(var r in data.rows.Where(r=>r.incomplete || r.f.failed).Take(8))
                    lines.Add(r.Path+" · "+string.Join(" · ",r.issues.Take(2)),warning:true);
            }
            else lines.Add(panel.note,warning:!panel.available);
            foreach(var group in panel.groups)
            {
                if(!panel.available && group.id==ReferenceClasses.Strict) continue;
                lines.Add(group.summary,()=>ShowQuery(ReferenceClasses.Filter(group.id)));
            }
            lines.Heading(L("扫描覆盖与使用状态","Coverage and usage"));
            foreach(var s in data.gaps) lines.Add(s,warning:true);
            if(data.gaps.Count==0) lines.Add(L("未报告全局缺口。静态分析仍无法证明资源永远不会被加载。","No global gap reported. Static reachability cannot prove an asset will never be requested."));
            lines.Add(L("查看未解析路径、远程配置与读取提示","Unresolved loads, remote configuration and diagnostics"),()=>ShowQuery("warnings:>0"));
            foreach(var group in data.rows.GroupBy(r=>r.state).OrderBy(g=>g.Key))
                lines.Add(Lang.State(group.Key)+"    "+group.Count()+"    "+Text.Bytes(group.Sum(r=>r.f.size)),()=>Narrow(group));
            lines.Heading(L("地区与平台","Regions and platforms"));
            var scopes=new Dictionary<string,List<Row>>();
            foreach(var row in data.rows) foreach(string scope in row.scopes)
            {
                if(!scopes.TryGetValue(scope,out var members)) scopes.Add(scope,members=new List<Row>());
                if(members.Count==0 || members[members.Count-1]!=row) members.Add(row);
            }
            scopeLabels=scopes.Keys.OrderBy(s=>s).ToArray();
            if(scopeLabels.Length==0) lines.Add(L("在设置中指定分组入口，或导入运行记录。","Configure scope roots or import a trace."));
            foreach(var name in scopeLabels)
            {
                var set=scopes[name];
                lines.Add(name+" · "+set.Count,()=>Narrow(set));
            }
            lines.Heading(L("检测记录","Scan notes"));
            foreach(string s in data.notices) lines.Add(s);
            return lines;
        }
        void Coverage()
        {
            Section(L("扫描覆盖与风险","Coverage and risks"));
            if(coverage==null) coverage=BuildCoverage();
            if(scopeLabels.Length>0)
            {
                EditorGUILayout.BeginHorizontal();
                scopeA=scopeLabels[EditorGUILayout.Popup(Math.Max(0,Array.IndexOf(scopeLabels,scopeA)),scopeLabels)];
                scopeB=scopeLabels[EditorGUILayout.Popup(Math.Max(0,Array.IndexOf(scopeLabels,scopeB)),scopeLabels)];
                if(B("A ∩ B")) Narrow(data.rows.Where(r=>r.scopes.Contains(scopeA)&&r.scopes.Contains(scopeB)));
                if(B("A − B")) Narrow(data.rows.Where(r=>r.scopes.Contains(scopeA)&&!r.scopes.Contains(scopeB)));
                if(B(L("无记录","Unknown"))) Narrow(data.rows.Where(r=>r.scopes.Count==0));
                EditorGUILayout.EndHorizontal();
            }
            coverage.Draw(ref mainScroll,Display.overscan);
        }
    }
}
