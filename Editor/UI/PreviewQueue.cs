using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEditor;

namespace Zxl.AssetAnalyzer
{
    // Only the most recent paint supplies work. Never load an asset from a GUI event.
    internal sealed class PreviewQueue
    {
        sealed class Entry
        {
            internal Texture image;
            internal int pendingId;
            internal bool unsupported;
            internal double nextPoll,deadline;
        }
        readonly Recent<Row,Entry> cache=new Recent<Row,Entry>();
        readonly List<Row> wanted=new List<Row>();
        readonly HashSet<Row> visible=new HashSet<Row>();
        int cursor;
        double lastMotion,lastRequest,nextWake,redrawAt;
        bool redraw;
        internal int Count=>cache.Count;
        internal int Pending=>wanted.Count;
        internal bool Active=>redraw || wanted.Count>0 || cache.Count>0;
        internal void Scrolling() {lastMotion=EditorApplication.timeSinceStartup;}
        internal void BeginPaint()
        {
            wanted.Clear();visible.Clear();cursor=0;nextWake=0;
            redraw=false;
        }
        internal void Clear()
        {
            // AssetPreview owns its textures. Do not destroy shared Unity objects.
            BeginPaint();cache.Clear();
        }
        internal Texture Request(Row row,Texture fallback,DisplayOptions options,bool priority=false)
        {
            if(!options.previews) return fallback;
            // Reserve one slot for the inspector. Overscan must never evict in-view hits.
            if(!priority && visible.Count>=options.thumbnails-1 && !visible.Contains(row)) return fallback;
            bool fresh=visible.Add(row);
            if(cache.TryGet(row,out Entry e))
            {
                if(e.image) return e.image;
                if(e.unsupported) return fallback;
                // Unity may have released the shared texture. Avoid re-requesting the same
                // evicted images in a repaint loop when the viewport exceeds Unity's cache.
                if(!ReferenceEquals(e.image,null)) {e.unsupported=true;return fallback;}
            }
            if(priority)
            {
                if(!fresh) wanted.Remove(row);
                wanted.Insert(0,row);
            }
            else if(fresh) wanted.Add(row);
            return fallback;
        }
        internal void FinishPaint()
        {
            if(visible.Count>0) lastRequest=EditorApplication.timeSinceStartup;
        }
        internal bool Tick(DisplayOptions options)
        {
            double now=EditorApplication.timeSinceStartup;
            if(options.evictIdle && cache.Count>0 && now-lastRequest>60) Clear();
            if(!options.previews || (options.defer && now-lastMotion<options.delay/1000.0)) return false;
            if(wanted.Count>0 && now>=nextWake)
            {
                int remaining=options.requests;
                double stop=now+options.milliseconds*.001;
                bool polling=false;
                for(int i=0;i<wanted.Count && remaining>0;i++)
                {
                    if(EditorApplication.timeSinceStartup>=stop) break;
                    if(cursor>=wanted.Count) cursor=0;
                    var row=wanted[cursor++];
                    if(!cache.TryGet(row,out var entry))
                    {
                        entry=new Entry();
                        cache.Put(row,entry,options.thumbnails);
                    }
                    if(entry.image || entry.unsupported) continue;
                    if(entry.nextPoll>now) {polling=true;continue;}
                    --remaining;
                    try
                    {
                        if(entry.pendingId!=0 && now<entry.deadline && AssetPreview.IsLoadingAssetPreview(entry.pendingId))
                        {
                            entry.nextPoll=now+.1;polling=true;continue;
                        }
                        var obj=entry.pendingId==0?AssetDatabase.LoadMainAssetAtPath(row.Path):EditorUtility.InstanceIDToObject(entry.pendingId);
                        if(!obj) {entry.unsupported=true;continue;}
                        if(entry.deadline==0) {entry.deadline=now+4;entry.pendingId=obj.GetInstanceID();}
                        entry.image=AssetPreview.GetAssetPreview(obj);
                        if(entry.image) redraw=true;
                        else if(now<entry.deadline && (AssetPreview.IsLoadingAssetPreview(entry.pendingId) || entry.nextPoll==0))
                        {
                            entry.nextPoll=now+.1;
                            polling=true;
                        }
                        else entry.unsupported=true;
                    }
                    catch(Exception e)
                    {
                        entry.unsupported=true;
                        Debug.LogWarning("Asset Analyzer preview · "+row.Path+" · "+e.Message);
                    }
                }
                if(remaining>0 && EditorApplication.timeSinceStartup<stop)
                {
                    if(polling) nextWake=now+.075;
                    else wanted.Clear();
                }
            }
            if(!redraw || now<redrawAt) return false;
            redraw=false;redrawAt=now+.05;return true;
        }
    }

    internal sealed partial class AnalyzerWindow
    {
        readonly PreviewQueue previews=new PreviewQueue();
        Texture PreviewIcon(Row r,bool priority=false)
        {
            if(!Painting) return null;
            return previews.Request(r,DisplayRow(r).icon,Display,priority);
        }
    }
}
