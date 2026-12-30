using System;
using System.Collections.Generic;
using System.Linq;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using UnityEngine;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;

namespace Zxl.AssetAnalyzer
{
    internal static class Reports
    {
        [Serializable] class Entry { public string AssetPath="", MainBundleName=""; }
        [Serializable] class Bundle
        {
            public string BundleName="";
            public long FileSize=-1;
            public string[] DependBundles=Array.Empty<string>();
            public Entry[] BundleContents=Array.Empty<Entry>();
        }
        [Serializable] class Yoo { public Entry[] AssetInfos=Array.Empty<Entry>(); public Bundle[] BundleInfos=Array.Empty<Bundle>(); }
        internal static BuildData UnityBuild(BuildReport report)
        {
            var data=new BuildData{source="Player · "+report.summary.platform,date=report.summary.buildEndedAt.ToUniversalTime().ToString("o")};
            foreach(var p in report.packedAssets)
            {
                var b=new BundleData {name=p.shortPath,source=data.source,bytes=0};
                foreach(var a in p.contents)
                {
                    if(string.IsNullOrEmpty(a.sourceAssetPath)) continue;
                    data.parts.Add(new BuildData.Part{path=a.sourceAssetPath,bytes=(long)a.packedSize});
                    b.assets.Add(a.sourceAssetPath); b.bytes+=(long)a.packedSize;
                }
                b.assets=b.assets.Distinct().ToList(); data.bundles.Add(b);
            }
            return data;
        }

        internal static BuildData ImportBuild(string file)
        {
            if(file.EndsWith(".buildreport",StringComparison.OrdinalIgnoreCase))
            {
                var build=AssetDatabase.LoadAssetAtPath<BuildReport>(FileUtil.GetProjectRelativePath(file));
                if(!build) throw new InvalidDataException("Select an imported .buildreport under Assets / 请选 Assets 内的构建报告");
                return UnityBuild(build);
            }
            string json=File.ReadAllText(file);
            if(json.Contains("\"parts\"") && json.Contains("\"bundles\"")) return JsonUtility.FromJson<BuildData>(json);
            var data=new BuildData{source=Path.GetFileName(file),date=File.GetLastWriteTimeUtc(file).ToString("o")};
            if(json.Contains("\"BundleInfos\""))
            {
                var report=JsonUtility.FromJson<Yoo>(json);
                foreach(var b in report.BundleInfos)
                    data.bundles.Add(new BundleData{name=b.BundleName,bytes=b.FileSize,source=data.source,
                        dependencies=(b.DependBundles??Array.Empty<string>()).ToList(),
                        assets=(b.BundleContents??Array.Empty<Entry>()).Select(v=>v.AssetPath)
                            .Concat(report.AssetInfos.Where(a=>a.MainBundleName==b.BundleName).Select(a=>a.AssetPath)).Distinct().ToList()});
            }
            else
            {
                // Addressables layout formats change by version. Keep path evidence even if sizes are missing.
                var group=new BundleData{name="Addressables layout",source=data.source};
                foreach(string line in json.Replace("\\/","/").Replace("{","\n{").Split('\n'))
                {
                    var bundle=Regex.Match(line,@"(?:^|""(?:Name|BundleName)""\s*:\s*""|Bundle\s+)([^""\r\n ]+\.bundle)");
                    if(bundle.Success) { group=new BundleData{name=bundle.Groups[1].Value,source=data.source}; data.bundles.Add(group); }
                    foreach(Match m in Regex.Matches(line,@"Assets/[^""\r\n,()]+?\.\w+(?=[""\s,)]|$)"))
                    {
                        if(!data.bundles.Contains(group)) data.bundles.Add(group);
                        string p=m.Value;
                        if(!group.assets.Contains(p)) group.assets.Add(p);
                        var size=Regex.Match(line,@"""SerializedSize""\s*:\s*(\d+)");
                        if(size.Success && long.TryParse(size.Groups[1].Value,out long n)) data.parts.Add(new BuildData.Part{path=p,bytes=n});
                    }
                }
            }
            if(!data.bundles.Any(b=>b.assets.Count>0)) throw new InvalidDataException("Unsupported or empty build report / 无法识别或报告为空");
            return data;
        }

        internal static void Merge(Index x,Resolver resolver)
        {
            var seen=new HashSet<string>();
            foreach(string p in Store.Files(Store.Traces))
            {
                TraceFile trace=Store.Read<TraceFile>(p);
                if(!seen.Add(trace.id)) continue;
                foreach(var e in trace.events)
                {
                    var targets=resolver.Find(e.path).ToList();
                    if(targets.Count==0) {x.notices.Add("Trace ? · "+e.path); continue;}
                    foreach(var r in targets)
                    {
                        string proof=e.utc+" · "+e.platform+"/"+e.region+" · "+e.scene+" · "+e.source;
                        if(targets.Count!=1) { r.Hint(Usage.Possible,proof); continue; }
                        if(!e.success) { r.failures++; r.Warn("Load failed · "+proof); r.Hint(Usage.Possible,e.path); continue; }
                        if(e.observed) r.observations++; else r.loads++;
                        if(string.IsNullOrEmpty(r.first) || string.CompareOrdinal(e.utc,r.first)<0) r.first=e.utc;
                        if(string.CompareOrdinal(e.utc,r.last)>0) r.last=e.utc;
                        if(e.native>0 && !(e.platform??"").EndsWith("Editor")) r.device=Math.Max(e.native,r.device);
                        r.Hint(e.observed?Usage.Observed:Usage.Loaded,proof);
                        string scope=(e.region+"/"+e.platform).Trim('/');
                        if(scope!="" && !r.scopes.Contains(scope)) r.scopes.Add(scope);
                    }
                }
            }
            var builds=Store.Files(Store.Builds);
            for(int i=0;i<builds.Length;i++)
            {
                var data=Store.Read<BuildData>(builds[i]);
                x.notices.Add("Build · "+data.date+" · "+data.source);
                if(i==0) x.bundles=data.bundles;
                foreach(var b in data.bundles)
                    foreach(var path in b.assets)
                        if(x.paths.TryGetValue(path,out Row row))
                        {
                            row.Hint(Usage.Collected,data.source+" · "+b.name);
                            if(i==0 && !row.bundles.Contains(b.name)) row.bundles.Add(b.name);
                        }
                // Some reports contain per-file bytes without a matching bundle entry.
                // Historical membership is still evidence, but only the latest build supplies sizes.
                foreach(var g in data.parts.GroupBy(a=>a.path))
                    if(x.paths.TryGetValue(g.Key,out var r))
                    {
                        if((r.referenceFacts&ReferenceFacts.Collected)==0)
                            r.Hint(Usage.Collected,"Build / 构建 · "+data.source);
                        if(i==0) r.packed=g.Sum(a=>a.bytes);
                    }
            }
            if(builds.Length==0)
                foreach(var g in x.rows.SelectMany(r=>r.bundles.Select(b=>(row:r,bundle:b))).GroupBy(t=>t.bundle))
                    x.bundles.Add(new BundleData{name=g.Key,source="Rules",assets=g.Select(t=>t.row.Path).Distinct().ToList(),
                        dependencies=g.SelectMany(t=>t.row.next).SelectMany(r=>r.bundles).Where(b=>b!=g.Key).Distinct().ToList()});
        }

        static string Escape(string s) => System.Security.SecurityElement.Escape(s??"");
        static string Csv(string s)
        {
            if(s.Length>0 && "=+-@\r\t".Contains(s[0])) s="'"+s;
            return "\""+s.Replace("\"","\"\"")+"\"";
        }
        internal static void Export(string path,Index index,List<Row> rows,IEnumerable<Column> fields)
        {
            var cols=fields.ToList();
            foreach(string key in new[]{"category","strict","potential"})
                if(!cols.Any(c=>c.key==key)) cols.Add(Columns.By[key]);
            string ext=Path.GetExtension(path).ToLowerInvariant();
            if(ext==".json")
            {
                var copy=JsonUtility.FromJson<Index>(JsonUtility.ToJson(index));
                copy.rows=rows; Store.Write(path,copy); return;
            }
            bool html=ext==".html",csv=ext==".csv";
            using(var w=new StreamWriter(path,false,new UTF8Encoding(true)))
            {
                if(html) w.Write("<!doctype html><meta charset=utf-8><title>Asset Analyzer</title><style>body{font:14px system-ui;background:#13202e;color:#dce9f3}table{border-collapse:collapse}td,th{padding:8px;border:1px solid #395067}th{background:#21415b;position:sticky;top:0}tr:nth-child(odd){background:#1c2e40}</style><h1>Asset Analyzer</h1><p>"+Escape(index.date)+" / "+rows.Count+" / "+Escape(string.Join(" · ",index.gaps))+"</p><table>");
                void Line(IEnumerable<string> cells,bool title)
                {
                    string t=title?"th":"td";
                    if(html) w.WriteLine("<tr>"+string.Concat(cells.Select(s=>"<"+t+">"+Escape(s)+"</"+t+">"))+"</tr>");
                    else w.WriteLine(string.Join(csv?",":"\t",cells.Select(s=>csv?Csv(s):s.Replace("\t"," ").Replace("\n"," "))));
                }
                Line(cols.Select(c=>c.title).Concat(new[]{"Path","GUID","Evidence","Warnings"}),true);
                foreach(var r in rows) Line(cols.Select(c=>c.Show(r)).Concat(new[]{r.Path,r.f.id,string.Join(" | ",r.evidence),string.Join(" | ",r.issues)}),false);
                if(html) w.Write("</table>");
            }
        }
    }

    internal class Capture : IPostprocessBuildWithReport,IPreprocessBuildWithReport
    {
        public int callbackOrder=>1000;
        public void OnPostprocessBuild(BuildReport report)
        {
            if(Store.Read<Preferences>(Store.Config)?.options.preflight!=true) return;
            try { Store.Write(Store.Builds+Store.Stamp+".json",Reports.UnityBuild(report)); }
            catch(Exception e) { Debug.LogWarning(e.Message); }
        }
        public void OnPreprocessBuild(BuildReport report)
        {
            if(Store.Read<Preferences>(Store.Config)?.options.preflight==true) AnalyzerCLI.Run();
        }
    }

    public static class AnalyzerCLI
    {
        public static void Run()
        {
            var prefs=Store.Read<Preferences>(Store.Config)??new Preferences();
            using(var scan=new Scan(prefs,Depth.Deep,null))
            {
                while(scan.Tick()) if(scan.progress==.45f) System.Threading.Thread.Sleep(5);
                var x=scan.result;
                Store.Write(Store.Base+"ci.json",x);
                Debug.Log("Asset Analyzer · "+x.rows.Count+" assets · "+x.rows.Count(r=>r.Candidate)+" candidates · "+x.gaps.Count+" gaps");
                if(Environment.GetCommandLineArgs().Contains("-assetAnalyzerStrict") && (x.limited || x.rows.Any(r=>r.missing>0)))
                    throw new BuildFailedException("Asset Analyzer · inspect "+Store.Base+"ci.json");
            }
        }
    }

    [InitializeOnLoad]
    internal static class PlayCapture
    {
        static double last;
        static readonly HashSet<string> seen=new HashSet<string>();
        static bool active;
        static PlayCapture() { EditorApplication.playModeStateChanged+=State; }
        static void State(PlayModeStateChange state)
        {
            if(state==PlayModeStateChange.EnteredPlayMode && Store.Read<Preferences>(Store.Config)?.options.recordPlay==true)
            {
                seen.Clear(); AssetTrace.Reset(); AssetTrace.Enabled=true; active=true;
                last=0; EditorApplication.update+=Observe;
            }
            if(state==PlayModeStateChange.ExitingPlayMode && active)
            {
                active=false; EditorApplication.update-=Observe; AssetTrace.Enabled=false;
                Store.Write(Store.Traces+Store.Stamp+".json",AssetTrace.Current);
            }
        }
        static void Observe()
        {
            if(!EditorApplication.isPlaying || EditorApplication.timeSinceStartup<last) return;
            last=EditorApplication.timeSinceStartup+2;
            for(int i=0;i<UnityEngine.SceneManagement.SceneManager.sceneCount;i++)
            {
                var scene=UnityEngine.SceneManagement.SceneManager.GetSceneAt(i);
                if(seen.Add(scene.path)) AssetTrace.Record(scene.path,null,"Open scene",observed:true,success:true);
                foreach(var o in EditorUtility.CollectDependencies(scene.GetRootGameObjects()))
                {
                    string path=AssetDatabase.GetAssetPath(o);
                    if(path.StartsWith("Assets/") && seen.Add(path)) AssetTrace.Record(path,o,"Scene dependencies",observed:true);
                }
            }
        }
    }
}
