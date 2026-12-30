using System;
using System.Collections.Generic;
using System.Linq;
using System.IO;
using System.Text.RegularExpressions;
using UnityEngine;
using UnityEditor;
using UnityEngine.SceneManagement;
using UnityEditor.SceneManagement;
using static Zxl.AssetAnalyzer.Lang;
using Object=UnityEngine.Object;

namespace Zxl.AssetAnalyzer
{
    internal sealed partial class AnalyzerWindow
    {
        bool reverse=true,fieldsOpen;
        int maxDepth=3;
        Vector2 treeScroll,graphOffset;
        float zoom=1;
        Row nodeFocus;
        readonly Dictionary<Row,Vector2> nodes=new Dictionary<Row,Vector2>();
        readonly List<(Row from,Row to)> edges=new List<(Row,Row)>();
        readonly HashSet<string> closed=new HashSet<string>();
        readonly List<(string text,Object obj)> locations=new List<(string,Object)>();
        Row movingNode;
        bool panning;
        Row treeRoot;
        Lines detailLines;
        List<Row> comparison;
        static readonly string[] DetailKeys={"size","imported","packed","memory","gpu","native","device","depsmemory","depssize","type","format","original","resolution","readable","mip","ref","indirect","deps","loads","last","copies","similar","group","scope"};
        static readonly string[] DirectionsEn={"Referenced by","Dependencies"},DirectionsCn={"谁引用了我","我依赖了谁"};
        readonly List<(Row row,int depth,bool expandable,GUIContent label)> branches=new List<(Row,int,bool,GUIContent)>();
        bool treeLimited;
        readonly Dictionary<Row,GUIContent> nodeLabels=new Dictionary<Row,GUIContent>();
        readonly Vector3[] arrow=new Vector3[3];
        GUIStyle nodeStyle;
        string nodeCount;
        void Detail()
        {
            var r=selected;
            if(r==null) { Label(L("单击资源查看详情，右键打开操作菜单。","Click a row or right-click for actions."));return; }
            var title=EditorGUILayout.GetControlRect(false,23);
            var image=EditorGUILayout.GetControlRect(false,position.height<680?48:92);
            if(Painting)
            {
                GUI.Label(title,DisplayRow(r).gridName,Header);
                var tex=PreviewIcon(r,true);
                if(tex) GUI.DrawTexture(image,tex,ScaleMode.ScaleToFit);
            }
            EditorGUILayout.BeginHorizontal();
            if(B(L("定位","Ping"))) Locate(r);
            if(B(L("引用","Uses"))) OpenTree(true);
            if(B(L("依赖","Deps"))) OpenTree(false);
            if(B("⋯",30)) RowMenu(r);
            EditorGUILayout.EndHorizontal();
            EditorGUI.BeginChangeCheck();
            EditorGUILayout.BeginHorizontal();
            r.mark.favorite=EditorGUILayout.ToggleLeft(L("收藏","Favorite"),r.mark.favorite,GUILayout.Width(92));
            bool keep=EditorGUILayout.ToggleLeft(L("白名单","Keep"),r.mark.keep);
            if(keep!=r.mark.keep) { r.mark.keep=keep;MarkStale(); }
            EditorGUILayout.EndHorizontal();
            r.mark.note=EditorGUILayout.TextField(r.mark.note??"");
            if(EditorGUI.EndChangeCheck()) Mark(r);
            bool expanded=EditorGUILayout.Foldout(fieldsOpen,L("全部字段","All fields"));
            if(fieldsOpen!=expanded) {fieldsOpen=expanded;detailLines=null;details=Vector2.zero;}
            if(detailLines==null && Event.current.type==EventType.Used) {Viewport();return;}
            if(detailLines==null) detailLines=Describe(r);
            detailLines.Draw(ref details,Display.overscan,split==2);
        }
        Lines Describe(Row r)
        {
            var lines=new Lines();
            lines.Add(r.Path);
            lines.Heading(L("引用分类","Reference class")+" · "+ReferenceClasses.Label(r.category));
            lines.Add(ReferenceClasses.Explain(r,data.referenceCoverage),warning:r.Strict);
            lines.Add(L("直接来源 ","Direct owners ")+r.prev.Count+L("   ·   间接来源 ","   ·   Indirect owners ")+r.indirect);
            if(r.Strict) lines.Add(L("理论可释放 ","Potential source bytes ")+Text.Bytes(r.potential)+
                L("   ·   预估内存 ","   ·   Est. RAM ")+Text.Bytes(r.f.memory));
            if(r.prev.Count>0) lines.Add(L("查看谁引用了我","Inspect owners"),()=>OpenTree(true));
            if(r.category==ReferenceClasses.Isolated)
                lines.Add(L("查看同一孤立组","Show entire island"),()=>ShowQuery("island:"+r.island+" sort:-size"));
            if(data.referenceCoverage!=ReferenceCoverage.Ready)
                lines.Add(L("查看分析覆盖","Check coverage"),()=>{page=Page.Scope;mainScroll=Vector2.zero;});
            lines.Add(Lang.State(r.state)+"   ·   "+L("风险 ","Risk ")+r.Risk+(r.hardLock?"   🔒":"")+
                (r.parent==null?"":"\n← "+r.parent),warning:r.Candidate);
            if(fieldsOpen)
            {
                // These two unbounded fields already have separate, navigable sections below.
                foreach(var c in Columns.All)
                    if(c.key!="issues" && c.key!="proof") lines.Add(c.title+"   "+c.Show(r));
            }
            else foreach(string k in DetailKeys)
            {
                var c=Columns.By[k]; string value=c.Show(r);
                if(value!="" && value!="—") lines.Add(c.title+"   "+value);
            }
            lines.Heading(L("依据与最短入口路径","Evidence and root path"));
            Row cursor=r;
            var seen=new HashSet<Row>();
            while(cursor!=null && seen.Add(cursor))
            {
                var step=cursor;
                lines.Add(step.f.Name,()=>Select(step));
                if(cursor.parent==null || !data.paths.TryGetValue(cursor.parent,out cursor)) break;
            }
            foreach(var s in r.evidence) lines.Add(s);
            if(r.Candidate) lines.Add(L("已扫描入口无可达路径。请核对远程配置、反射和动态拼接。","Unreachable from scanned roots. Review remote and generated paths."));
            if(r.Duplicate)
            {
                lines.Heading(L("相同内容","Identical files"));
                foreach(var a in data.rows.Where(a=>a.f.hash==r.f.hash).OrderByDescending(a=>a.prev.Count))
                    lines.Add(a.f.Name+" · "+a.prev.Count,()=>Select(a));
            }
            lines.Heading(L("引用位置","Reference locations"));
            lines.Add(L("检查序列化字段","Inspect serialized fields"),()=>FindFields(r));
            foreach(var v in locations)
            {
                if(v.obj) lines.Add(v.text,()=>{if(v.obj){Selection.activeObject=v.obj;EditorGUIUtility.PingObject(v.obj);}});
                else lines.Add(v.text);
            }
            if(r.issues.Count>0) lines.Heading(L("诊断","Diagnostics")+" · "+r.issues.Count);
            foreach(string s in r.issues) lines.Add(s,warning:true);
            return lines;
        }
        static string Hierarchy(Transform t)
        {
            var list=new Stack<string>();
            while(t!=null){list.Push(t.name);t=t.parent;}
            return string.Join("/",list);
        }
        void FindFields(Row target)
        {
            detailLines=null; locations.Clear();
            foreach(var owner in target.prev)
            {
                var objects=new List<Object>();
                if(owner.f.Ext=="unity")
                {
                    var scene=SceneManager.GetSceneByPath(owner.Path);
                    if(!scene.isLoaded) { locations.Add((owner.Path+L(" · 打开该场景后再检查"," · Open scene to inspect"),AssetDatabase.LoadMainAssetAtPath(owner.Path)));continue; }
                    foreach(var go in scene.GetRootGameObjects()) objects.AddRange(go.GetComponentsInChildren<Component>(true));
                }
                else
                {
                    var obj=AssetDatabase.LoadMainAssetAtPath(owner.Path);
                    if(obj is GameObject go) objects.AddRange(go.GetComponentsInChildren<Component>(true));
                    else if(!owner.f.Code) objects.AddRange(AssetDatabase.LoadAllAssetsAtPath(owner.Path));
                }
                foreach(var obj in objects.Where(a=>a))
                {
                    using(var so=new SerializedObject(obj))
                    {
                        var p=so.GetIterator();
                        while(p.Next(true))
                            if(p.propertyType==SerializedPropertyType.ObjectReference && p.objectReferenceValue &&
                                AssetDatabase.GetAssetPath(p.objectReferenceValue)==target.Path)
                            {
                                var where=obj is Component c?Hierarchy(c.transform):obj.name;
                                locations.Add((owner.f.Name+" / "+where+" · "+obj.GetType().Name+"."+p.propertyPath,obj));
                            }
                    }
                }
            }
            if(locations.Count==0) locations.Add((L("没有可定位的开放场景或序列化字段。","No resolvable serialized fields in loaded owners."),null));
        }
        void ResetNavigation()
        {
            nodeFocus=treeRoot=movingNode=null;
            panning=false;treeScroll=graphOffset=Vector2.zero;
        }
        void OpenTree(bool upstream)
        {
            reverse=upstream;view=View.Tree;ResetNavigation();
        }
        bool Navigation()
        {
            EditorGUILayout.BeginHorizontal();
            bool up=GUILayout.Toolbar(reverse?0:1,en?DirectionsEn:DirectionsCn)==0;
            int depth=EditorGUILayout.IntSlider(maxDepth,1,12,GUILayout.MaxWidth(180));
            if(up!=reverse || depth!=maxDepth) {reverse=up;maxDepth=depth;ResetNavigation();}
            if(B(L("重置","Reset"),62)) {closed.Clear();ResetNavigation();zoom=1;}
            EditorGUILayout.EndHorizontal();
            if(selected==null) {Label(L("先在列表中选择一个资源","Select a resource first"));return false;}
            return true;
        }
        List<Row> Links(Row row)=>reverse?row.prev:row.next;
        void BuildTree()
        {
            treeRoot=selected;branches.Clear();treeLimited=false;
            var visited=new HashSet<Row>();
            void Branch(Row r,int level)
            {
                if(branches.Count>=1500) {treeLimited=true;return;}
                bool repeat=!visited.Add(r);
                var links=Links(r);
                bool expandable=!repeat && links.Count>0 && level<maxDepth;
                var label=(repeat?"↪ ":"")+r.f.Name+(r.cycle?"  ↻":"")+"   "+Text.Bytes(r.f.size)+"  ["+links.Count+"]";
                branches.Add((r,level,expandable,new GUIContent(label,r.Path)));
                if(!expandable || closed.Contains(r.f.id)) return;
                foreach(var next in links) {Branch(next,level+1);if(treeLimited) break;}
            }
            Branch(selected,0);
        }
        void Tree()
        {
            if(!Navigation()) return;
            if(treeRoot!=selected) BuildTree();
            if(treeLimited) Label(L("显示前 1500 个节点，点击子节点继续。","First 1500 nodes. Click a branch to drill down."));
            var area=Viewport();
            if(SkipViewport) return;
            var slice=StartRows(area,ref treeScroll,branches.Count,23);
            float w=ContentWidth(area);
            Row focus=null;
            for(int i=slice.first;i<slice.end;i++)
            {
                var b=branches[i];
                float x=Mathf.Min(b.depth*15,w*.4f),y=i*23;
                if(b.expandable)
                {
                    bool open=!closed.Contains(b.row.f.id);
                    if(GUI.Toggle(new Rect(x,y+2,17,18),open,GUIContent.none,EditorStyles.foldout)!=open)
                    {
                        if(open) closed.Add(b.row.f.id);else closed.Remove(b.row.f.id);
                        treeRoot=null;
                    }
                }
                if(GUI.Button(new Rect(x+18,y,w-x-48,22),b.label,EditorStyles.label)) focus=b.row;
                if(GUI.Button(new Rect(w-28,y,28,21),"◎")) Locate(b.row);
            }
            GUI.EndScrollView();
            if(focus!=null) Select(focus);
        }
        void BuildGraph()
        {
            nodeFocus=selected;nodes.Clear();edges.Clear();
            var q=new Queue<(Row r,int depth)>();q.Enqueue((selected,0));
            var counts=new int[maxDepth+1];nodes.Add(selected,new Vector2(16,24));
            while(q.Count>0)
            {
                var cur=q.Dequeue();
                if(cur.depth>=maxDepth) continue;
                foreach(var other in Links(cur.r))
                {
                    if(!nodes.ContainsKey(other))
                    {
                        if(nodes.Count>=250) continue;
                        int d=cur.depth+1;
                        nodes.Add(other,new Vector2(16+226*d,24+counts[d]++*62)); q.Enqueue((other,d));
                    }
                    edges.Add(reverse?(other,cur.r):(cur.r,other));
                }
            }
            nodeCount=nodes.Count+(nodes.Count==250?" / 250":"");
            nodeLabels.Clear();
            foreach(var r in nodes.Keys)
                nodeLabels.Add(r,new GUIContent("  "+r.f.Name+"\n  "+Text.Bytes(r.f.size)+" · "+r.prev.Count+(r.cycle?" ↻":""),r.Path));
        }
        void Nodes()
        {
            if(!Navigation())return;
            if(nodeFocus!=selected) BuildGraph();
            EditorGUILayout.BeginHorizontal();
            GUILayout.Label(L("滚轮缩放 · 拖动节点或背景 · 双击展开","Zoom, drag nodes or background, double click to focus"),Small);
            GUILayout.Label(nodeCount,GUILayout.Width(58));
            if(B("DOT",46)) ExportGraph();
            EditorGUILayout.EndHorizontal();
            var canvas=GUILayoutUtility.GetRect(100,100000,100,100000,GUILayout.ExpandHeight(true));
            if(SkipViewport) return;
            GUI.BeginGroup(canvas);
            var e=Event.current; var size=new Vector2(176,44);
            Rect viewport=new Rect(Vector2.zero,canvas.size);
            if(Painting) EditorGUI.DrawRect(viewport,new Color(.09f,.12f,.16f));
            if(viewport.Contains(e.mousePosition) && e.type==EventType.ScrollWheel)
            {
                float before=zoom; zoom=Mathf.Clamp(zoom-e.delta.y*.055f,.25f,2);
                graphOffset=e.mousePosition-(e.mousePosition-graphOffset)*(zoom/before);e.Use();
            }
            if(Painting)
            {
                Color previous=Handles.color;
                foreach(var edge in edges)
                {
                    Vector2 a=graphOffset+(nodes[edge.from]+size/2)*zoom,b=graphOffset+(nodes[edge.to]+size/2)*zoom;
                    if(Mathf.Max(a.x,b.x)<-5 || Mathf.Max(a.y,b.y)<-5 ||
                        Mathf.Min(a.x,b.x)>viewport.width+5 || Mathf.Min(a.y,b.y)>viewport.height+5) continue;
                    var tint=edge.from.cycle&&edge.to.cycle?amber:new Color(.4f,.64f,.74f,.7f);
                    Handles.DrawBezier(a,b,a+(b-a)*.4f,b-(b-a)*.4f,tint,null,2);
                    Vector2 mid=(a+b)/2;
                    if(!viewport.Contains(mid)) continue;
                    Vector2 dir=(b-a).normalized,normal=new Vector2(-dir.y,dir.x)*4;
                    Handles.color=tint;
                    arrow[0]=mid+dir*5;arrow[1]=mid-dir*5+normal;arrow[2]=mid-dir*5-normal;
                    Handles.DrawAAConvexPolygon(arrow);
                }
                Handles.color=previous;
                if(nodeStyle==null) nodeStyle=new GUIStyle(EditorStyles.whiteLabel){clipping=TextClipping.Clip};
                nodeStyle.fontSize=Mathf.Clamp((int)(11*zoom),7,17);
            }
            if(Painting || (GUI.enabled && e.type==EventType.MouseDown)) foreach(var pair in nodes)
            {
                var r=pair.Key; Rect box=new Rect(graphOffset+pair.Value*zoom,size*zoom);
                if(!box.Overlaps(viewport)) continue;
                if(Painting)
                {
                    EditorGUI.DrawRect(box,r==selected?new Color(.12f,.44f,.52f):new Color(.21f,.28f,.37f));
                    EditorGUI.DrawRect(new Rect(box.x,box.y,4,box.height),r.prev.Count>1?amber:Tint(r));
                    GUI.Label(box,nodeLabels[r],nodeStyle);
                }
                if(box.Contains(e.mousePosition) && e.type==EventType.MouseDown)
                { if(e.clickCount>1) Select(r);else movingNode=r; e.Use(); }
            }
            if(e.type==EventType.MouseDown && viewport.Contains(e.mousePosition)) {panning=true;e.Use();}
            if(e.type==EventType.MouseDrag && (movingNode!=null || panning))
            {
                if(movingNode!=null && nodes.ContainsKey(movingNode)) nodes[movingNode]+=e.delta/zoom;
                else graphOffset+=e.delta;
                e.Use();Repaint();
            }
            if(e.rawType==EventType.MouseUp) { movingNode=null;panning=false;}
            GUI.EndGroup();
        }
        void ExportGraph()
        {
            string p=EditorUtility.SaveFilePanel("Graphviz","",selected.f.Name,"dot");
            if(p=="") return;
            string Id(Row r)=>"\""+r.Path.Replace("\"","\\\"")+"\"";
            File.WriteAllText(p,"digraph Assets {\n"+string.Join("\n",nodes.Keys.Select(n=>Id(n)+";"))+"\n"+
                string.Join("\n",edges.Select(e=>Id(e.from)+" -> "+Id(e.to)+";"))+"\n}");
        }
        void CompareRows()
        {
            if(comparison==null)
                comparison=chosen.Where(data.ids.ContainsKey).Take(12).Select(id=>data.ids[id]).ToList();
            if(comparison.Count==0) {Label(L("勾选资源后对比，最多同时显示 12 个。","Check up to 12 items to compare."));return;}
            var area=Viewport();
            if(SkipViewport) return;
            const float labelWidth=118,width=174,stride=23;
            const int head=6;
            var slice=StartRows(area,ref mainScroll,head+Columns.All.Count,stride,labelWidth+width*comparison.Count);
            int first=Math.Max(0,slice.first-head),end=slice.end-head;
            if(Painting && mainScroll.x<labelWidth)
                for(int j=first;j<end;j++)
                    GUI.Label(new Rect(0,(head+j)*stride,labelWidth,stride),Columns.All[j].title,EditorStyles.boldLabel);
            for(int i=0;i<comparison.Count;i++)
            {
                float x=labelWidth+width*i;
                if(x+width<=mainScroll.x || x>=mainScroll.x+area.width) continue;
                var r=comparison[i];
                if(slice.first<head)
                {
                    var icon=PreviewIcon(r);
                    if(icon) GUI.DrawTexture(new Rect(x,0,width-5,110),icon,ScaleMode.ScaleToFit);
                    if(GUI.Button(new Rect(x,112,width-5,22),r.f.Name)) Select(r);
                }
                if(!Painting) continue;
                var cached=DisplayRow(r);
                for(int j=first;j<end;j++)
                    GUI.Label(new Rect(x,(head+j)*stride,width-5,stride),cached.Cell(r,Columns.All[j]));
            }
            GUI.EndScrollView();
        }
    }
}
