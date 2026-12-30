using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace Zxl.AssetAnalyzer
{
    // Display settings are deliberately outside Options, which is part of the scan cache key.
    [Serializable] internal sealed class DisplayOptions
    {
        public int mode=1, thumbnails=256, requests=3, delay=150, overscan=3, milliseconds=4;
        public bool previews=true, defer=true, evictIdle=true;
        internal void Set(int preset)
        {
            mode=preset;
            if(preset==3) return;
            thumbnails=preset==0?96:preset==1?256:512;
            requests=preset==0?1:preset==1?3:5;
            delay=preset==0?260:preset==1?150:75;
            overscan=preset==0?1:preset==1?3:5;
            milliseconds=preset==0?2:preset==1?4:6;
            previews=defer=evictIdle=true;
        }
        internal void Normalize()
        {
            mode=Mathf.Clamp(mode,0,3); thumbnails=Mathf.Clamp(thumbnails,64,1024);
            requests=Mathf.Clamp(requests,1,10); delay=Mathf.Clamp(delay,0,500);
            overscan=Mathf.Clamp(overscan,0,8); milliseconds=Mathf.Clamp(milliseconds,1,12);
        }
    }

    internal readonly struct Slice
    {
        public readonly int first,end;
        public Slice(int count,float y,float height,float stride,int padding)
        {
            float top=Mathf.Clamp(y,0,Mathf.Max(0,count*stride-height));
            first=Math.Max(0,Mathf.FloorToInt(top/stride)-padding);
            end=Math.Min(count,Mathf.CeilToInt((top+height)/stride)+padding);
        }
    }

    internal sealed class Recent<TKey,TValue>
    {
        readonly LinkedList<TKey> order=new LinkedList<TKey>();
        readonly Dictionary<TKey,(LinkedListNode<TKey> link,TValue value)> byKey=
            new Dictionary<TKey,(LinkedListNode<TKey>,TValue)>();
        internal int Count=>byKey.Count;
        internal bool TryGet(TKey key,out TValue value)
        {
            if(!byKey.TryGetValue(key,out var entry)) {value=default;return false;}
            if(entry.link!=order.First) {order.Remove(entry.link);order.AddFirst(entry.link);}
            value=entry.value;
            return true;
        }
        internal void Put(TKey key,TValue value,int capacity)
        {
            Remove(key);
            byKey.Add(key,(order.AddFirst(key),value));
            while(order.Count>capacity) Remove(order.Last.Value);
        }
        internal void Remove(TKey key)
        {
            if(!byKey.TryGetValue(key,out var entry)) return;
            order.Remove(entry.link);byKey.Remove(key);
        }
        internal void Clear() {byKey.Clear();order.Clear();}
    }

    internal sealed partial class AnalyzerWindow
    {
        DisplayOptions Display=>prefs.display;
        static Rect Viewport()=>GUILayoutUtility.GetRect(40,100000,48,100000,GUILayout.ExpandWidth(true),GUILayout.ExpandHeight(true));
        static float ContentWidth(Rect area)=>Mathf.Max(1,area.width-18);
        static bool SkipViewport=>Event.current.type==EventType.Layout || Event.current.type==EventType.Used;
        static bool Painting=>Event.current.type==EventType.Repaint;
        static bool PointerEvent
        {
            get
            {
                var type=Event.current.type;
                return type==EventType.MouseDown || type==EventType.MouseUp || type==EventType.MouseDrag || type==EventType.ContextClick;
            }
        }

        Slice StartRows(Rect area,ref Vector2 pos,int count,float stride,float width=0,int padding=-1)
        {
            var before=pos;
            pos=GUI.BeginScrollView(area,pos,new Rect(0,0,Mathf.Max(ContentWidth(area),width),Mathf.Max(1,count*stride)));
            if(pos!=before) previews.Scrolling();
            return new Slice(count,pos.y,area.height,stride,padding<0?Display.overscan:padding);
        }

        // Variable-height labels are measured once per width. Find the visible rows by binary search.
        sealed class Lines
        {
            sealed class Line
            {
                public GUIContent content;
                public Action action;
                public bool heading,warning;
                public float start,height;
            }
            readonly List<Line> entries=new List<Line>();
            float width=-1,total;
            static GUIStyle linkStyle;
            static GUIStyle Link=>linkStyle??(linkStyle=new GUIStyle(EditorStyles.helpBox){
                wordWrap=true,alignment=TextAnchor.MiddleLeft,fontSize=12,padding=new RectOffset(8,5,4,4)});
            static GUIStyle Style(Line line)=>line.heading?Header:line.action!=null?Link:line.warning?EditorStyles.helpBox:Wrap;
            internal void Add(string text,Action action=null,bool warning=false,bool heading=false)
            {
                entries.Add(new Line{content=new GUIContent(text),action=action,warning=warning,heading=heading});
                width=-1;
            }
            internal void Heading(string title)=>Add(title,heading:true);
            internal void Draw(ref Vector2 scroll,int overscan,bool resizing=false)
            {
                Rect area=Viewport();
                if(SkipViewport) return;
                float target=Mathf.Floor(ContentWidth(area));
                if(width!=target && (!resizing || width<0))
                {
                    width=target;total=0;
                    foreach(var row in entries)
                    {
                        row.start=total;
                        row.height=row.heading?30:Mathf.Max(21,Mathf.Ceil(Style(row).CalcHeight(row.content,Mathf.Max(1,width-8)))+4);
                        total+=row.height;
                    }
                }
                scroll=GUI.BeginScrollView(area,scroll,new Rect(0,0,target,Mathf.Max(1,total)));
                int lo=0,hi=entries.Count;
                while(lo<hi)
                {
                    int m=lo+(hi-lo)/2;
                    var line=entries[m];
                    if(line.start+line.height<scroll.y) lo=m+1;
                    else hi=m;
                }
                Action click=null;
                for(int i=Math.Max(0,lo-overscan);i<entries.Count;i++)
                {
                    var line=entries[i];
                    if(line.start>scroll.y+area.height+overscan*24) break;
                    Rect box=new Rect(4,line.start+1,Mathf.Max(1,target-8),line.height-2);
                    if(line.action!=null)
                    {
                        if(GUI.Button(box,line.content,Link)) click=line.action;
                        EditorGUIUtility.AddCursorRect(box,MouseCursor.Link);
                    }
                    else if(Painting) GUI.Label(box,line.content,Style(line));
                    if(Painting && (line.action!=null || line.warning))
                        EditorGUI.DrawRect(new Rect(1,box.y,2,box.height),line.warning?amber:new Color(.24f,.65f,.62f));
                }
                GUI.EndScrollView();
                if(click!=null) Run(click);
            }
        }

        sealed class CachedRow
        {
            internal GUIContent name,gridName,stats;
            internal Texture icon;
            internal readonly Dictionary<Column,GUIContent> cells=new Dictionary<Column,GUIContent>();
            internal CachedRow(Row r)
            {
                string file=r.f.Name;
                name=new GUIContent((r.mark.favorite?"★ ":"")+file,r.Path);
                gridName=new GUIContent(file,r.Path);
                stats=new GUIContent(Text.Bytes(r.f.size)+" · "+Text.Bytes(r.f.memory));
                icon=AssetDatabase.GetCachedIcon(r.Path);
            }
            // Avoid materializing a long evidence/diagnostics string to display one short cell.
            static string Compact(List<string> items)
            {
                if(items.Count==0) return "";
                if(items.Count==1) return items[0]??"";
                int length=0,count=0;
                while(count<items.Count)
                {
                    length+=(items[count]?.Length??0)+(count>0?3:0);
                    if(length>1024) break;
                    ++count;
                }
                if(count==items.Count) return string.Join(" · ",items);
                if(count==0) return items[0];
                return string.Join(" · ",items.GetRange(0,count))+"…";
            }
            internal GUIContent Cell(Row row,Column col)
            {
                if(cells.TryGetValue(col,out var value)) return value;
                string text=col.key=="issues"?Compact(row.issues):col.key=="proof"?Compact(row.evidence):col.Show(row);
                if(text.Length>1024) text=text.Substring(0,1024)+"…";
                return cells[col]=new GUIContent(text,text);
            }
        }
        readonly Recent<Row,CachedRow> rowCache=new Recent<Row,CachedRow>();
        CachedRow DisplayRow(Row row)
        {
            if(!rowCache.TryGet(row,out var value)) rowCache.Put(row,value=new CachedRow(row),640);
            return value;
        }
        void RefreshDisplay()
        {
            rowCache.Clear(); previews.Clear();
            folderIndex=null; visibleFolders=null; treeRoot=null; detailLines=null;
            groupCache=null; overview=null; referencePanel=null; coverage=null; packLines=null; ResetReports();
            recoveryLines=null; nodeFocus=null; modules=null; comparison=null;
            columnNames=null;bundleSummary=null;scopeLabels=null;headers.Clear();
            nodes.Clear();edges.Clear();nodeLabels.Clear();branches.Clear();
            ReleaseMap();pageCheckDirty=true;
        }
    }
}
