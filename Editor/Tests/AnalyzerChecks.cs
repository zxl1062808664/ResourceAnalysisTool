using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace Zxl.AssetAnalyzer
{
    // Deliberately in-memory fixtures. No project assets or test package are required.
    public static class AnalyzerChecks
    {
        static void Expect(bool value,string message)
        {
            if(!value) throw new InvalidOperationException("Asset Analyzer · "+message);
        }
        static Row Fixture(string key,Usage use=Usage.Candidate,long memory=-1)
        {
            return new Row{state=use,f=new FileInfoRow{path="Assets/"+key+".png",type="Texture2D",id=key,hash=key,memory=memory,size=100}};
        }
        static void Connect(Row parent,Row child) {parent.f.deps.Add(child.Path);}
        static Index Make(params Row[] rows)
        {
            var x=new Index{mode=Depth.Deep,rows=rows.ToList()};
            x.Wire(new Preferences());
            foreach(var progress in Graph.Analyze(x,new Options())) { }
            return x;
        }
        static void CheckReferenceClasses()
        {
            var root=Fixture("entry",Usage.Root);
            var image=Fixture("A",memory:4096);
            var zero=Fixture("warning");zero.Warn("Review atlas");
            var old=Fixture("unusedPrefab");var linked=Fixture("usedByOldPrefab");
            Connect(old,linked);
            var history=Fixture("archivedScene",Usage.Historic);var past=Fixture("past");
            Connect(history,past);
            var editor=Fixture("tool",Usage.Editor);var editorImage=Fixture("editorImage");
            editor.Hint(Usage.Editor,"Editor");editor.hardLock=true;editor.Hint(Usage.Protected,"Keep");
            Connect(editor,editorImage);
            var pack=Fixture("packed");pack.package="YooAsset";pack.Hint(Usage.Collected,"YooAsset");
            var maybe=Fixture("maybe");maybe.Hint(Usage.Possible,"unresolved address");
            root.outgoing.Add(maybe.Path);root.possibleLinks=new HashSet<string>{maybe.Path};
            var active=Fixture("active");Connect(root,active);
            var kept=Fixture("protected",Usage.Protected);kept.hardLock=true;
            var mixed=Fixture("mixed");Connect(editor,mixed);Connect(history,mixed);
            var index=Make(root,image,zero,old,linked,history,past,editor,editorImage,pack,maybe,active,kept,mixed);
            var examples=new[]{image,zero,linked,past,editorImage,pack,maybe,active,kept};
            Expect(examples.Length==ReferenceClasses.All.Length,"reference class count");
            for(int i=0;i<examples.Length;i++)
            {
                var id=ReferenceClasses.All[i];
                Expect(examples[i].category==id,"reference class "+id);
                var exact=new Query("category:="+id);
                Expect(examples.Count(exact.match)==1 && exact.match(examples[i]),"exact class filter "+id);
                Expect(new Query(ReferenceClasses.Filter(id)).match(examples[i]),"reference preset "+id);
            }
            Expect(mixed.category==ReferenceClasses.Unknown,"mixed history and editor evidence");
            Expect(image.Strict && image.potential==image.f.size && new Query("name:=A.png strict:true").match(image),"unreferenced A.png");
            Expect(new Query(ReferenceClasses.Textures).match(image) && !new Query(ReferenceClasses.Textures).match(linked),"texture preset");
            Expect(new Query("ref:0").match(root) && !root.Strict && !pack.Strict,"zero owners may still be used");
            Expect(old.island==linked.island && !linked.Strict && linked.potential==0,"unreachable owner still references image");
            var cycleA=Fixture("left");var cycleB=Fixture("right");Connect(cycleA,cycleB);Connect(cycleB,cycleA);
            Make(Fixture("scene",Usage.Root),cycleA,cycleB);
            Expect(cycleA.category==ReferenceClasses.Isolated && cycleB.category==ReferenceClasses.Isolated,"unreachable cycle");
            var totals=new ReferenceTotals();
            totals.Add(image);totals.Add(linked);
            Expect(totals.count==2 && totals.bytes==200 && totals.potential==100 && totals.unknown==1 &&
                totals.Memory.StartsWith("≥ "),"partial memory and potential bytes");
            var order=new List<Row>{linked,image};
            new Layout{sorts=new Query("sort:-potential,name").order}.Apply(order);
            Expect(order[0]==image,"potential bytes sorting");
            var roundtrip=JsonUtility.FromJson<Index>(JsonUtility.ToJson(index));
            roundtrip.Wire(new Preferences());
            Expect(roundtrip.paths[image.Path].Strict && roundtrip.paths[linked.Path].category==ReferenceClasses.Isolated,
                "reference class persistence");

            void Reject(string name,Action<Row> change)
            {
                var r=Fixture(name);var x=Make(Fixture("scene",Usage.Root),r);
                change(r);ReferenceClasses.Classify(x);
                Expect(!r.Strict && r.potential==0,"strict exclusion "+name);
            }
            Reject("indirect",r=>r.indirect=1);
            Reject("guidEvidence",r=>r.Note("code or config"));
            Reject("kept",r=>r.mark.keep=true);
            Reject("locked",r=>r.hardLock=true);
            Reject("hybrid",r=>r.assembly="HotUpdate");
            Reject("address",r=>r.address="Assets/Key");
            Reject("collector",r=>r.collector="Assets/Art");
            Reject("bundle",r=>r.bundles.Add("Shared"));
            Reject("buildPart",r=>r.packed=0);
            Reject("load",r=>r.loads=1);
            Reject("observed",r=>r.observations=1);
            Reject("failure",r=>r.failures=1);
            Reject("missing",r=>r.missing=1);
            Reject("risk",r=>r.Warn("warning"));
            Reject("emptyHash",r=>r.f.hash=null);
            foreach(var mode in new[]{Depth.Quick,Depth.Full})
            {
                index.mode=mode;ReferenceClasses.Classify(index);
                Expect(!image.Strict && image.potential<0,"strict requires deep scan");
            }
            index.mode=Depth.Deep;linked.incomplete=true;ReferenceClasses.Classify(index);
            Expect(index.referenceCoverage==ReferenceCoverage.Skipped && !image.Strict,"skipped file could hide an owner");
            linked.incomplete=false;ReferenceClasses.Classify(index);
            Expect(image.Strict,"complete coverage restores classes");
            index.skippedRules=true;ReferenceClasses.Classify(index);
            Expect(!image.Strict && index.referenceCoverage==ReferenceCoverage.RulesDisabled,"disabled project loaders");
            index.skippedRules=false;
            ReferenceClasses.Classify(index,true);
            Expect(index.rows.All(r=>!r.Strict && r.potential<0),"stale index invalidation");
            index.Gap("late gap");ReferenceClasses.Classify(index);
            Expect(!image.Strict && image.category==ReferenceClasses.Unknown,"late coverage failure");
        }
        static void CheckScrolling()
        {
            var empty=new Slice(0,23,650,25,3);
            Expect(empty.first==0 && empty.end==0,"empty viewport");
            var first=new Slice(4,-9,800,25,3);
            Expect(first.first==0 && first.end==4,"small list and negative scroll");
            var middle=new Slice(100000,250001,500,25,3);
            Expect(middle.first==9997 && middle.end==10024,"partially visible rows and overscan");
            var last=new Slice(100000,3000000,500,25,0);
            Expect(last.first==99980 && last.end==100000,"last screen after resizing");
            var shrink=new Slice(5,4000,50,25,1);
            Expect(shrink.first==2 && shrink.end==5,"scroll after filtering");
            for(int i=0;i<10000;i++)
            {
                var range=new Slice(100000,i*257,601,25,3);
                Expect(range.first>=0 && range.end<=100000 && range.end>range.first && range.end-range.first<=32,
                    "work bounded by viewport");
            }

            var recent=new Recent<int,string>();
            recent.Put(1,"a",2);recent.Put(2,"b",2);
            Expect(recent.TryGet(1,out var firstValue) && firstValue=="a","cache hit");
            recent.Put(3,"c",2);
            Expect(!recent.TryGet(2,out _) && recent.Count==2,"least recently used eviction");
            recent.Put(1,"changed",1);
            Expect(recent.Count==1 && recent.TryGet(1,out var changed) && changed=="changed","cache resize and update");
            recent.Clear();Expect(recent.Count==0,"empty cache");

            var old=new Preferences{display=null};old.NormalizeDisplay();
            Expect(old.display.mode==1 && old.display.previews && old.display.thumbnails==256,"legacy display defaults");
            string rules=JsonUtility.ToJson(old.options);
            old.display.Set(0);int fastCount=old.display.thumbnails;
            old.display.Set(2);
            Expect(old.display.thumbnails>fastCount && JsonUtility.ToJson(old.options)==rules,"display independent of scan rules");
            var settings=new DisplayOptions{requests=0,delay=-1,overscan=99,milliseconds=100,thumbnails=1};
            settings.Normalize();
            Expect(settings.requests==1 && settings.delay==0 && settings.overscan==8 && settings.milliseconds==12 && settings.thumbnails==64,
                "custom display limits");

            // Scheduling only. Never tick the queue or request actual assets in these checks.
            var queue=new PreviewQueue();
            var focus=Fixture("focus");
            queue.BeginPaint();
            queue.Request(focus,null,settings);
            queue.Request(focus,null,settings,true);
            Expect(queue.Pending==1,"deduplicate preview requests");
            queue.BeginPaint();
            for(int i=0;i<200;i++) queue.Request(Fixture(i.ToString()),null,settings);
            Expect(queue.Pending==settings.thumbnails-1,"reserve space for the inspector");
            queue.Request(focus,null,settings,true);
            Expect(queue.Pending==settings.thumbnails,"bound preview work");
            queue.BeginPaint();
            Expect(queue.Pending==0,"drop stale viewport requests");
            settings.previews=false;queue.Request(focus,null,settings,true);
            Expect(queue.Pending==0,"icon-only mode");
        }
        static void CheckGuide()
        {
            var chapters=GuideBook.Chapters;
            Expect(chapters.Length==Enum.GetValues(typeof(GuideTopic)).Length,"guide chapter count");
            foreach(var chapter in chapters)
            {
                Expect(chapter!=null && chapter.entries.Count>0 && !string.IsNullOrWhiteSpace(chapter.Title(false)) &&
                    !string.IsNullOrWhiteSpace(chapter.Title(true)),"missing guide chapter");
                var ids=new HashSet<string>();
                foreach(var entry in chapter.entries)
                {
                    Expect(!string.IsNullOrWhiteSpace(entry.id) && ids.Add(entry.id),"guide section ID");
                    Expect(!string.IsNullOrWhiteSpace(entry.Title(false)) && !string.IsNullOrWhiteSpace(entry.Title(true)) &&
                        !string.IsNullOrWhiteSpace(entry.Body(false)) && !string.IsNullOrWhiteSpace(entry.Body(true)),
                        "guide translation "+entry.id);
                    if(entry.query!=null) Expect(new Query(entry.query).match!=null,"guide query "+entry.id);
                }
            }
            var hits=new List<GuidePoint>();
            void Find(string keyword,GuideTopic topic,string id)
            {
                GuideBook.Search(keyword,hits);
                Expect(hits.Count(p=>p.chapter==(int)topic && chapters[p.chapter].entries[p.section].id==id)==1,
                    "guide search "+keyword);
            }
            Find("内存分析",GuideTopic.Memory,"bytes");
            Find("  hYBrIdClr ",GuideTopic.Modules,"hybrid");
            Find("sort:-waste",GuideTopic.Duplicates,"duplicate");
            Find("AssetAnalyzerBackups~/",GuideTopic.Safety,"isolate");
            Find("name:=A.png",GuideTopic.Status,"strict");
            var guide=GuideBook.Context(Page.Browser,View.Table,0,true,false,false,0,"strict:true sort:-memory");
            Expect(guide.chapter==(int)GuideTopic.Status && chapters[guide.chapter].entries[guide.section].id=="strict",
                "strict filter context");
            GuideBook.Search("   ",hits);
            Expect(hits.Count==0,"clear guide search");
            void Route(Page page,GuideTopic topic,string id,View view=View.Table,int tab=0,
                bool index=true,bool scanning=false,bool editing=false,int metric=0)
            {
                var at=GuideBook.Context(page,view,tab,index,scanning,editing,metric);
                Expect(at.chapter==(int)topic && chapters[at.chapter].entries[at.section].id==id,
                    "guide context "+page+" / "+id);
            }
            Route(Page.Overview,GuideTopic.Start,"first",index:false);
            Route(Page.Overview,GuideTopic.Start,"overview");
            Route(Page.Browser,GuideTopic.Scan,"progress",scanning:true,index:false);
            Route(Page.Browser,GuideTopic.Browse,"grid",View.Grid);
            Route(Page.Browser,GuideTopic.Links,"graph",View.Nodes);
            Route(Page.Browser,GuideTopic.Memory,"stats",View.Stats,metric:8);
            Route(Page.Browser,GuideTopic.Search,"builder",editing:true);
            Route(Page.Scope,GuideTopic.Status,"coverage");
            Route(Page.Packs,GuideTopic.Modules,"packs");
            Route(Page.History,GuideTopic.History,"import",index:false);
            Route(Page.Recovery,GuideTopic.Safety,"restore",index:false);
            Route(Page.Setup,GuideTopic.Modules,"extensions",index:false);
            Route(Page.Setup,GuideTopic.Scan,"roots",tab:1);
            Route(Page.Setup,GuideTopic.Scan,"rules",tab:2);
            Route(Page.Setup,GuideTopic.Status,"regions",tab:3);
            Route(Page.Setup,GuideTopic.History,"settings",tab:4);
            Route(Page.Setup,GuideTopic.Display,"modes",tab:5);
        }
        [MenuItem("Tools/Asset Analyzer/Run in-memory checks")]
        public static void Run()
        {
            CheckGuide();
            CheckReferenceClasses();
            CheckScrolling();
            Expect(Measurements.TextureBytes(4096,4096,1,1,4,false)==67108864,"RGBA32");
            Expect(Measurements.TextureBytes(4,4,4,4,8,true)==24,"compressed mip minimum");
            Expect(Measurements.TextureBytes(7,9,4,4,16,false)==96,"block rounding");
            var root=Fixture("root",Usage.Root);
            var a=Fixture("A",memory:32L*1024*1024);
            var b=Fixture("B",memory:32L*1024*1024);
            var shared=Fixture("shared",memory:1024);
            var outside=Fixture("outside");
            var c=Fixture("C");var d=Fixture("D");
            Connect(root,a);Connect(root,b);Connect(a,shared);Connect(b,shared);
            Connect(c,d);Connect(d,c);
            var index=Make(root,a,b,shared,outside,c,d);
            Expect(shared.prev.Count==2 && shared.indirect==1,"direct and transitive incoming references");
            Expect(shared.depth==2 && shared.state==Usage.Indirect,"shortest path");
            Expect(root.depSize==400 && root.depMemory==67109888 && root.partial,"shared dependencies counted once");
            Expect(c.island==d.island && c.island!=outside.island && d.cycle && c.cycle,"orphan cycle");
            Expect(Vault.Block(index,new[]{c})!=null && Vault.Block(index,new[]{c,d})==null,"orphan group guard");
            Expect(Vault.Block(index,new[]{root})!=null,"root protection");
            outside.mark.keep=true;
            Expect(Vault.Block(index,new[]{outside})!=null,"manual protection");
            index.limited=true;Expect(Vault.Block(index,new[]{c,d})!=null,"coverage guard");
            var query=new Query("(t:Texture AND memory:>=32MB) NOT name:=B.png sort:-memory,name top:5");
            Expect(query.match(a) && !query.match(b) && !query.match(root) && query.top==5,"combined query");
            Expect(new Query("memory:?").match(root) && !new Query("memory:<1MB").match(root),"unknown metrics");
            Expect(new Query("regex:\"Assets/[AB]\\.png\"").match(b),"regex");
            var layout=new Layout{sorts=query.order};var list=new List<Row>{root,b,a,shared};
            layout.Apply(list); Expect(list.SequenceEqual(new[]{a,b,shared,root}),"descending and tie break");
            layout.sorts[0].desc=false; layout.Apply(list);
            Expect(list.SequenceEqual(new[]{shared,a,b,root}),"unknown last ascending");
            var dynamicRoot=Fixture("link",Usage.Dynamic); Connect(dynamicRoot,c);
            Make(dynamicRoot,c,d); Expect(!d.Candidate,"dynamic transitive protection");
            var cached=JsonUtility.FromJson<Index>(JsonUtility.ToJson(index));
            cached.Wire(new Preferences());
            Expect(cached.paths[a.Path].prev.Count==1,"cache round trip");
            Debug.Log("Asset Analyzer · in-memory checks passed.");
        }
    }
}
