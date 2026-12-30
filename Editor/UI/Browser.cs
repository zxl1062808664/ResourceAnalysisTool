using System;
using System.Linq;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using UnityEditor;
using static Zxl.AssetAnalyzer.Lang;

namespace Zxl.AssetAnalyzer
{
    internal sealed partial class AnalyzerWindow
    {
        int pageNumber,pageSize,grab=-1,resize=-1,split;
        float grabX;
        bool moving;
        readonly HashSet<string> collapsed=new HashSet<string>();
        sealed class FolderItem
        {
            internal string path;
            internal int level;
            internal GUIContent title;
        }
        List<FolderItem> folders,visibleFolders;
        Index folderIndex;
        GUIStyle cell;
        readonly Dictionary<Column,GUIContent> headers=new Dictionary<Column,GUIContent>();
        readonly List<Column> tableColumns=new List<Column>();
        readonly List<float> widths=new List<float>();
        static readonly int[] PageSizes={0,50,100,500};
        static readonly string[] PageLabelsEn={"All","50","100","500"},PageLabelsCn={"连续","50","100","500"};
        static readonly string[] ViewsEn={"List","Grid","Folders","Tree","Graph","Map","Charts","Compare"};
        static readonly string[] ViewsCn={"列表","缩略图","目录","引用树","关系图","矩形图","统计","对比"};
        bool pageCheckDirty=true,pageChecked;
        string totalLabel;
        void UpdateTotalLabel()
        {
            totalLabel=result.Count+"  ·  "+Text.Bytes(source)+L("    内存 ","    Est. ")+(missingEstimates>0 && estimated>=0?"≥ ":"")+Text.Bytes(estimated);
        }
        bool AllChecked()
        {
            if(!pageCheckDirty) return pageChecked;
            pageCheckDirty=false;
            pageChecked=Count>0 && chosen.Count>=Count;
            for(int i=Offset;pageChecked && i<Offset+Count;i++) pageChecked=chosen.Contains(result[i].f.id);
            return pageChecked;
        }
        int Offset=>pageSize==0?0:pageNumber*pageSize;
        int Count=>pageSize==0?result.Count:Math.Min(pageSize,result.Count-Offset);
        IEnumerable<Row> Current=>result.Skip(Offset).Take(Count);
        void Browser()
        {
            EditorGUILayout.BeginHorizontal(EditorStyles.toolbar);
            if(GUILayout.Button("☰",EditorStyles.toolbarButton,GUILayout.Width(32))) side=!side;
            var old=view;
            view=(View)GUILayout.Toolbar((int)view,en?ViewsEn:ViewsCn,EditorStyles.toolbarButton,GUILayout.Width(430));
            if(old!=view) {scroll=Vector2.zero; mainScroll=Vector2.zero;previews.BeginPaint();}
            if(view==View.Grid) layout.thumb=GUILayout.HorizontalSlider(layout.thumb,74,230,GUILayout.Width(90));
            GUILayout.FlexibleSpace();
            if(GUILayout.Button(L("快捷筛选","Presets"),EditorStyles.toolbarDropDown)) Presets();
            if(GUILayout.Button(L("条件","Filters"),EditorStyles.toolbarButton)) editing=!editing;
            if(GUILayout.Button(L("排序","Sort"),EditorStyles.toolbarDropDown)) SortMenu();
            if(GUILayout.Button(L("列设置","Columns"),EditorStyles.toolbarDropDown)) ColumnMenu();
            if(GUILayout.Button(L("详情","Info"),EditorStyles.toolbarButton)) detail=!detail;
            EditorGUILayout.EndHorizontal();
            EditorGUILayout.BeginHorizontal();
            if(B(L("全部","All"),55)) {ResetScope();Filter();}
            if(folder!="" && B(folder,148)) {folder=""; Filter();}
            if(subset!=null && B(L("子集 ×","Subset ×"),76)) {subset=null;Filter();}
            GUI.SetNextControlName("aa-query");
            string value=EditorGUILayout.TextField(query,EditorStyles.toolbarSearchField);
            if(value!=query){ query=value; refreshAt=EditorApplication.timeSinceStartup+.22; }
            if(B("×",24)) {query="";Filter();}
            if(B(L("去除筛选","Reset search"),102)) {query="";subset=null;folder="";Filter();}
            if(B(L("保存方案","Save preset"),104)) saving=!saving;
            if(B(L("导出","Export"),70)) ExportMenu();
            EditorGUILayout.EndHorizontal();
            if(saving) PresetEditor();
            if(editing) Conditions();
            EditorGUILayout.BeginHorizontal();
            if(side)
            {
                layout.left=Mathf.Clamp(layout.left,125,position.width*.3f);
                EditorGUILayout.BeginVertical(GUILayout.Width(layout.left));
                Folders();
                EditorGUILayout.EndVertical();
                Split(1);
            }
            EditorGUILayout.BeginVertical(GUILayout.ExpandWidth(true));
            if(view==View.Table || view==View.Grid)
            {
                EditorGUILayout.BeginHorizontal(EditorStyles.toolbar);
                if(GUILayout.Button(L("批量选择","Select"),EditorStyles.toolbarDropDown,GUILayout.Width(94))) ChooseMenu();
                GUILayout.Label(totalLabel,EditorStyles.miniLabel);
                GUILayout.FlexibleSpace();
                int k=EditorGUILayout.Popup(Array.IndexOf(PageSizes,pageSize),en?PageLabelsEn:PageLabelsCn,EditorStyles.toolbarPopup,GUILayout.Width(68));
                int size=PageSizes[k]; if(size!=pageSize) {pageCheckDirty=true;pageSize=size; pageNumber=0; scroll=Vector2.zero;}
                if(pageSize>0)
                {
                    int pages=Math.Max(1,(result.Count+pageSize-1)/pageSize);
                    if(GUILayout.Button("‹",EditorStyles.toolbarButton) && pageNumber>0) {pageCheckDirty=true;pageNumber--;scroll=Vector2.zero;}
                    GUILayout.Label((pageNumber+1)+"/"+pages,EditorStyles.miniLabel);
                    if(GUILayout.Button("›",EditorStyles.toolbarButton) && pageNumber<pages-1) {pageCheckDirty=true;pageNumber++;scroll=Vector2.zero;}
                }
                EditorGUILayout.EndHorizontal();
                var rect=GUILayoutUtility.GetRect(100,100000,60,100000,GUILayout.ExpandHeight(true),GUILayout.ExpandWidth(true));
                if(view==View.Table) Table(rect); else Grid(rect);
            }
            else if(view==View.Tree) Tree();
            else if(view==View.Nodes) Nodes();
            else if(view==View.Compare) CompareRows();
            else Statistics();
            EditorGUILayout.EndVertical();
            if(detail)
            {
                Split(2);
                layout.right=Mathf.Clamp(layout.right,205,position.width*.38f);
                EditorGUILayout.BeginVertical(GUILayout.Width(layout.right)); Detail(); EditorGUILayout.EndVertical();
            }
            EditorGUILayout.EndHorizontal();
            Bottom();
        }
        void Split(int id)
        {
            Rect r=GUILayoutUtility.GetRect(5,5,0,100000,GUILayout.ExpandHeight(true));
            EditorGUIUtility.AddCursorRect(r,MouseCursor.ResizeHorizontal);
            EditorGUI.DrawRect(r,new Color(0,0,0,.12f));
            Event e=Event.current;
            if(e.type==EventType.MouseDown && r.Contains(e.mousePosition)) {split=id; e.Use();}
            if(split==id && e.type==EventType.MouseDrag)
            {
                if(split==1) layout.left+=e.delta.x; else layout.right-=e.delta.x;
                e.Use(); Repaint();
            }
            if(e.rawType==EventType.MouseUp) split=0;
        }
        void RefreshFolders()
        {
            if(folderIndex!=data)
            {
                folderIndex=data;
                var map=new Dictionary<string,(int count,long size)>();
                foreach(var r in data.rows)
                    for(string dir=r.f.Dir;dir.Length>0;dir=Path.GetDirectoryName(dir)?.Replace('\\','/')??"")
                    { map.TryGetValue(dir,out var v); map[dir]=(v.count+1,v.size+r.f.size); }
                folders=map.OrderBy(k=>k.Key+"/",StringComparer.Ordinal).Select(k=>new FolderItem{
                    path=k.Key,level=k.Key.Count(c=>c=='/'),
                    title=new GUIContent(Path.GetFileName(k.Key)+"  "+k.Value.count,k.Key+"\n"+Text.Bytes(k.Value.size))}).ToList();
                visibleFolders=null;
            }
            if(visibleFolders!=null) return;
            visibleFolders=new List<FolderItem>(folders.Count);
            int skipLevel=int.MaxValue;
            foreach(var f in folders)
            {
                if(f.level>skipLevel) continue;
                visibleFolders.Add(f);
                skipLevel=collapsed.Contains(f.path)?f.level:int.MaxValue;
            }
        }
        void Folders()
        {
            RefreshFolders();
            EditorGUILayout.BeginHorizontal(EditorStyles.toolbar);
            GUILayout.Label(L("目录","Folders"),EditorStyles.boldLabel);
            if(GUILayout.Button("+",EditorStyles.toolbarButton,GUILayout.Width(24))) {collapsed.Clear();visibleFolders=null;}
            if(GUILayout.Button("−",EditorStyles.toolbarButton,GUILayout.Width(24)))
            {
                foreach(var f in folders) if(f.path!="Assets") collapsed.Add(f.path);
                visibleFolders=null;
            }
            EditorGUILayout.EndHorizontal();
            if(visibleFolders==null) RefreshFolders();
            var area=Viewport();
            if(SkipViewport) return;
            bool inFolders=area.Contains(Event.current.mousePosition);
            var slice=StartRows(area,ref folderScroll,visibleFolders.Count,21);
            string fold=null;
            for(int i=slice.first;i<slice.end;i++)
            {
                var f=visibleFolders[i];
                var rect=new Rect(0,i*21,ContentWidth(area),21);
                if(folder==f.path && Painting) EditorGUI.DrawRect(rect,new Color(.2f,.55f,.8f,.34f));
                float ind=Math.Min(layout.left*.32f,10*f.level);
                if(GUI.Button(new Rect(ind,rect.y,16,20),collapsed.Contains(f.path)?"▸":"▾",EditorStyles.miniLabel)) fold=f.path;
                if(GUI.Button(new Rect(ind+17,rect.y,rect.width-ind-17,20),f.title,EditorStyles.label))
                { folder=f.path; subset=null; Filter(); }
                if(inFolders && GUI.enabled && Event.current.type==EventType.ContextClick && rect.Contains(Event.current.mousePosition))
                {
                    var m=new GenericMenu(); var dir=f.path;
                    Item(m,L("选择整个目录","Select subtree"),()=>Choose(data.rows.Where(r=>Text.At(r.Path,dir)),1));
                    Item(m,L("取消此目录","Deselect subtree"),()=>Choose(data.rows.Where(r=>Text.At(r.Path,dir)),0));
                    Item(m,L("新建入口","Add as root"),()=>{ Opt.roots+=";"+dir; MarkStale(); Save(); });
                    Item(m,L("复制路径","Copy path"),()=>EditorGUIUtility.systemCopyBuffer=dir);
                    m.ShowAsContext();Event.current.Use();
                }
            }
            GUI.EndScrollView();
            if(fold!=null)
            {
                if(!collapsed.Remove(fold)) collapsed.Add(fold);
                visibleFolders=null;Repaint();
            }
        }

        void Cell(Rect rc,Column c,Row row,CachedRow cached)
        {
            if(c.key=="status") EditorGUI.DrawRect(new Rect(rc.x,rc.y+7,3,10),Tint(row));
            if(c.key=="category")
            {
                Color color=row.Strict?accent:row.category==ReferenceClasses.Confirmed?new Color(.92f,.43f,.32f):
                    row.category==ReferenceClasses.Unknown?Color.gray:row.category==ReferenceClasses.Possible?
                    new Color(1f,.54f,.18f):amber;
                EditorGUI.DrawRect(new Rect(rc.x,rc.y+5,3,15),color);
            }
            rc.x+=5;rc.width-=7;
            GUI.Label(rc,cached.Cell(row,c),cell);
        }
        void HeaderCell(Rect rect,Column c,int i)
        {
            if(!headers.TryGetValue(c,out var title))
            {
                int rank=layout.sorts.FindIndex(s=>s.key==c.key);
                var label=c.title+(rank<0?"":(layout.sorts[rank].desc?" ↓":" ↑")+(rank+1));
                headers.Add(c,title=new GUIContent(label,c.key+" · Shift + Click"));
            }
            var border=new Rect(rect.xMax-4,rect.y,6,rect.height);
            EditorGUI.DrawRect(rect,EditorGUIUtility.isProSkin?new Color(.215f,.23f,.26f):new Color(.8f,.82f,.84f));
            EditorGUI.DrawRect(new Rect(rect.xMax-1,rect.y,1,rect.height),new Color(0,0,0,.24f));
            EditorGUIUtility.AddCursorRect(border,MouseCursor.ResizeHorizontal);
            var e=Event.current;
            GUI.Label(new Rect(rect.x+4,rect.y,rect.width-6,rect.height),title,EditorStyles.boldLabel);
            if(e.type==EventType.MouseDown && e.button==0 && rect.Contains(e.mousePosition))
            {
                if(border.Contains(e.mousePosition))
                {
                    if(e.clickCount==2)
                    {
                        float w=result.Take(200).Select(r=>cell.CalcSize(DisplayRow(r).Cell(r,c)).x).DefaultIfEmpty(80).Max()+28;
                        if(i==0) layout.nameWidth=Mathf.Clamp(w,120,440);else layout.Width(c,w);
                    }
                    else resize=i;
                }
                else {grab=i; grabX=e.mousePosition.x;moving=false;}
                e.Use();
            }
            if(e.type==EventType.ContextClick && rect.Contains(e.mousePosition))
            {
                var m=new GenericMenu();
                Item(m,L("升序","Ascending"),()=>SortBy(c.key,false));
                Item(m,L("降序","Descending"),()=>SortBy(c.key,true));
                Item(m,L("追加排序","Add sort"),()=>{DropQuerySort();layout.Click(c.key,true); Filter();});
                if(i>0) Item(m,L("隐藏","Hide"),()=>layout.visible.Remove(c.key));
                m.ShowAsContext();e.Use();
            }
            if(e.type==EventType.MouseDrag)
            {
                if(resize==i)
                {
                    if(i==0) layout.nameWidth=Mathf.Clamp(layout.nameWidth+e.delta.x,110,440);
                    else layout.Width(c,layout.Width(c)+e.delta.x);
                    e.Use();Repaint();
                }
                else if(grab==i && Math.Abs(e.mousePosition.x-grabX)>5){moving=true;Repaint();}
            }
            if(moving && rect.Contains(e.mousePosition)) EditorGUI.DrawRect(new Rect(rect.x,rect.y,3,rect.height),accent);
            if(e.type==EventType.MouseUp && grab>=0 && rect.Contains(e.mousePosition))
            {
                if(moving && i>0 && grab>0 && grab<=layout.visible.Count)
                {
                    string k=layout.visible[grab-1];layout.visible.RemoveAt(grab-1);layout.visible.Insert(i-1,k);
                }
                else if(!moving && grab==i) { layout.Click(c.key,e.shift); DropQuerySort(); Filter(); }
                grab=-1;e.Use();
            }
        }
        void Table(Rect area)
        {
            if(SkipViewport) return;
            if(cell==null) cell=new GUIStyle(EditorStyles.label){alignment=TextAnchor.MiddleLeft,clipping=TextClipping.Clip,wordWrap=false};
            float h=25,nw=layout.nameWidth,width=nw;
            tableColumns.Clear();widths.Clear();
            foreach(string key in layout.visible)
            {
                if(key=="name" || !Columns.By.TryGetValue(key,out Column c)) continue;
                float w=layout.Width(c);width+=w;widths.Add(w);tableColumns.Add(c);
            }
            var e=Event.current;
            var body=new Rect(area.x,area.y+h,area.width,Mathf.Max(10,area.height-h));
            bool inBody=body.Contains(e.mousePosition);
            var slice=StartRows(body,ref scroll,Count,h,width);
            float fx=layout.frozen?scroll.x:0;
            bool paint=Painting;
            for(int i=slice.first;i<slice.end;i++)
            {
                var r=result[i+Offset];
                Rect line=new Rect(0,i*h,Mathf.Max(body.width,width),h);
                bool check=chosen.Contains(r.f.id);
                if(paint)
                {
                    var cached=DisplayRow(r);
                    Color back=selected==r?new Color(.13f,.4f,.6f,.7f):check?new Color(.1f,.52f,.45f,.34f):new Color(.4f,.45f,.5f,i%2==0?.09f:.01f);
                    EditorGUI.DrawRect(line,back);
                    float x=nw;
                    for(int j=0;j<tableColumns.Count && x<scroll.x+area.width;j++)
                    {
                        float w=widths[j];
                        if(x+w>scroll.x+(layout.frozen?nw:0)) Cell(new Rect(x,line.y,w,h),tableColumns[j],r,cached);
                        x+=w;
                    }
                    if(layout.frozen)
                    {
                        var pinned=new Rect(fx,line.y,nw,h);
                        EditorGUI.DrawRect(pinned,EditorGUIUtility.isProSkin?new Color(.19f,.2f,.21f):new Color(.82f,.83f,.84f));
                        EditorGUI.DrawRect(pinned,back);
                    }
                    if(cached.icon) GUI.DrawTexture(new Rect(fx+25,line.y+3,18,18),cached.icon,ScaleMode.ScaleToFit);
                    GUI.Label(new Rect(fx+48,line.y,nw-50,h),cached.name,cell);
                }
                if(GUI.Toggle(new Rect(fx+3,line.y+3,18,18),check,GUIContent.none)!=check) {Toggle(r,e.shift); Select(r);}
                if(inBody && GUI.enabled && PointerEvent) Handle(line,r);
            }
            GUI.EndScrollView();
            GUI.BeginGroup(new Rect(area.x,area.y,area.width,h));
            float offset=nw-scroll.x;
            float cutoff=layout.frozen?nw:0;
            for(int i=0;i<tableColumns.Count;i++)
            {
                float w=widths[i]; var rect=new Rect(offset,0,w,h);
                if(rect.xMax>cutoff && rect.x<area.width) {rect.xMin=Mathf.Max(cutoff,rect.xMin); HeaderCell(rect,tableColumns[i],i+1);}
                offset+=w;
            }
            float left=layout.frozen?0:-scroll.x;
            HeaderCell(new Rect(left+22,0,nw-22,h),Columns.By["name"],0);
            bool all=AllChecked();
            if(GUI.Toggle(new Rect(left+3,3,19,19),all,GUIContent.none)!=all) Choose(Current,all?0:1);
            GUI.EndGroup();
            if(e.rawType==EventType.MouseUp) {grab=resize=-1;moving=false;}
        }
        void Grid(Rect a)
        {
            if(SkipViewport) return;
            int n=Math.Max(1,(int)(ContentWidth(a)/layout.thumb));
            float w=ContentWidth(a)/n,h=w+46;
            int rows=(Count+n-1)/n;
            bool inGrid=a.Contains(Event.current.mousePosition);
            var slice=StartRows(a,ref scroll,rows,h,padding:0);
            int start=slice.first*n,end=Math.Min(Count,slice.end*n);
            for(int i=start;i<end;i++)
            {
                var r=result[i+Offset];
                Rect box=new Rect((i%n)*w,(i/n)*h,w-4,h-5);
                if(Painting)
                {
                    var cached=DisplayRow(r);
                    EditorGUI.DrawRect(box,selected==r?new Color(.15f,.4f,.6f,.5f):new Color(0,0,0,.12f));
                    Texture tex=PreviewIcon(r);
                    if(tex) GUI.DrawTexture(new Rect(box.x+6,box.y+4,box.width-12,w-8),tex,ScaleMode.ScaleToFit);
                    EditorGUI.DrawRect(new Rect(box.x,box.yMax-3,box.width,3),Tint(r));
                    GUI.Label(new Rect(box.x,box.y+w,box.width,20),cached.gridName,EditorStyles.centeredGreyMiniLabel);
                    GUI.Label(new Rect(box.x,box.y+w+18,box.width,18),cached.stats,EditorStyles.centeredGreyMiniLabel);
                }
                bool check=chosen.Contains(r.f.id);
                if(GUI.Toggle(new Rect(box.x+3,box.y+4,21,19),check,GUIContent.none)!=check) Toggle(r,Event.current.shift);
                if(inGrid && GUI.enabled && PointerEvent) Handle(box,r);
            }
            if(Painting && Display.previews)
            {
                for(int i=end;i<Math.Min(Count,end+n*Display.overscan);i++) previews.Request(result[i+Offset],null,Display);
                for(int i=start-1;i>=Math.Max(0,start-n*Display.overscan);i--) previews.Request(result[i+Offset],null,Display);
            }
            GUI.EndScrollView();
        }
        void Handle(Rect box,Row r)
        {
            var e=Event.current;
            if(!box.Contains(e.mousePosition)) return;
            if(e.type==EventType.ContextClick) {Select(r); RowMenu(r); e.Use();}
            else if(e.type==EventType.MouseDown && e.button==0)
            {
                Select(r);
                if(e.clickCount==2) AssetDatabase.OpenAsset(AssetDatabase.LoadMainAssetAtPath(r.Path));
                else if(e.control || e.command || e.shift) Toggle(r,e.shift);
                else anchor=r;
                e.Use();
            }
        }
        void Toggle(Row r,bool range)
        {
            if(locked) return;
            int a=range?result.IndexOf(anchor):-1,b=range?result.IndexOf(r):-1;
            if(range && a>=0 && b>=0) Choose(result.Skip(Math.Min(a,b)).Take(Math.Abs(b-a)+1),1);
            else Choose(new[]{r},2);
            anchor=r;
        }
        void Choose(IEnumerable<Row> set,int mode)
        {
            if(locked) return;
            foreach(var r in set.ToArray())
            {
                if(mode==0 || (mode==2 && chosen.Contains(r.f.id))) chosen.Remove(r.f.id);
                else chosen.Add(r.f.id);
            }
            Recount();
        }
    }
}
