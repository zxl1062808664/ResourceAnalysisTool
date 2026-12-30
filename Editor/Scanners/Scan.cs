using System;
using System.IO;
using System.Collections.Generic;
using System.Linq;
using System.Diagnostics;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;
using UnityEditor;

namespace Zxl.AssetAnalyzer
{
    internal sealed class Scan : IDisposable
    {
        readonly Preferences prefs;
        readonly Index old;
        readonly Options o;
        readonly IEnumerator<float> steps;
        readonly CancellationTokenSource cancel=new CancellationTokenSource();
        internal readonly Index result=new Index();
        internal bool paused;
        internal string phase;
        internal float progress;
        internal int reused;
        internal Scan(Preferences prefs,Depth depth,Index previous)
        {
            this.prefs=prefs;
            o=prefs.options;
            old=previous;
            result.mode=depth;
            steps=Run().GetEnumerator();
        }

        internal bool Tick()
        {
            if(paused) return true;
            var t=Stopwatch.StartNew();
            do
            {
                if(!steps.MoveNext()) return false;
                progress=steps.Current;
                if(waiting) break;
            } while(t.ElapsedMilliseconds<Math.Max(2,o.budgetMs));
            return true;
        }
        bool waiting;
        public void Dispose() { cancel.Cancel(); steps.Dispose(); cancel.Dispose(); }
        static string[] Paths() => AssetDatabase.GetAllAssetPaths().Where(p=>p.StartsWith("Assets/",StringComparison.Ordinal)
            && !AssetDatabase.IsValidFolder(p)).OrderBy(p=>p,StringComparer.Ordinal).ToArray();

        internal static string Key(Options opt)
        {
            var files=new[]{"ProjectSettings/GraphicsSettings.asset","ProjectSettings/ProjectSettings.asset","ProjectSettings/QualitySettings.asset",
                "ProjectSettings/EditorBuildSettings.asset","ProjectSettings/HybridCLRSettings.asset","Packages/manifest.json"};
            return JsonUtility.ToJson(opt)+EditorUserBuildSettings.activeBuildTarget+
                string.Join(",",files.Concat(Store.Files(Store.Traces)).Concat(Store.Files(Store.Builds))
                    .Select(s=>s+File.GetLastWriteTimeUtc(s).Ticks))+
                string.Join(",",EditorBuildSettings.scenes.Where(s=>s.enabled).Select(s=>s.path));
        }

        internal static bool Current(Index x,Options opt)
        {
            if(x.key!=Key(opt) || !Paths().SequenceEqual(x.rows.Select(r=>r.Path))) return false;
            return x.rows.All(r=>Same(r.f,r.Path,AssetDatabase.AssetPathToGUID(r.Path))
                && r.f.artifactKey==AssetDatabase.GetAssetDependencyHash(r.Path).ToString());
        }
        static bool Same(FileInfoRow f,string path,string id)
        {
            var file=new FileInfo(path);
            return f.id==id && file.Exists && file.LastWriteTimeUtc.Ticks==f.modified && file.Length==f.size &&
                File.GetLastWriteTimeUtc(path+".meta").Ticks==f.metaTime;
        }

        IEnumerable<float> Run()
        {
            var x=result;
            x.date=DateTime.UtcNow.ToString("o"); x.target=EditorUserBuildSettings.activeBuildTarget.ToString();
            x.key=Key(o); x.inspectionKey=JsonUtility.ToJson(o)+x.target+x.mode+Application.unityVersion;
            phase="Index / 建立索引";
            var paths=Paths();
            bool incremental=old!=null && old.inspectionKey==x.inspectionKey;
            if(!o.inspectObjects) x.Gap("Object inspection disabled / 未检查对象");
            if(x.mode!=Depth.Deep) x.Gap("Deep scan required / 需要深度扫描");
            if(paths.Length==0) x.Gap("No assets / 资源列表为空");
            var refresh=new List<FileInfoRow>();
            for(int i=0;i<paths.Length;i++)
            {
                string p=paths[i],id=AssetDatabase.AssetPathToGUID(p);
                if(id.Length==0) { x.Gap("No GUID · "+p); continue; }
                FileInfoRow f=new FileInfoRow{path=p,id=id,type="Unknown"};
                try
                {
                    string key=AssetDatabase.GetAssetDependencyHash(p).ToString();
                    if(incremental && old.paths.TryGetValue(p,out Row before) && !before.f.failed &&
                        before.f.artifactKey==key && Same(before.f,p,id))
                    { f=before.f; reused++; }
                    else
                    {
                        var file=new FileInfo(p);
                        f.artifactKey=key; f.modified=file.LastWriteTimeUtc.Ticks; f.created=file.CreationTimeUtc.Ticks;
                        f.size=file.Length; f.metaTime=File.GetLastWriteTimeUtc(p+".meta").Ticks;
                        f.type=AssetDatabase.GetMainAssetTypeAtPath(p)?.Name ?? f.Ext;
                        f.deps=AssetDatabase.GetDependencies(p,false).Where(a=>a!=p && a.StartsWith("Assets/",StringComparison.Ordinal)).Distinct().ToList();
                        if(f.size==0) f.warnings.Add("Empty file / 空文件");
                        if(x.mode!=Depth.Quick)
                        {
                            refresh.Add(f);
                            f.imported=Measurements.ArtifactBytes(id);
                            Measurements.Read(f,o);
                        }
                    }
                }
                catch(Exception e) { f.failed=true; f.warnings.Add(e.Message); x.Gap("Read failure / 无法读取 · "+p); }
                x.rows.Add(new Row{f=f,issues=f.warnings.ToList(),missing=f.warnings.Count(s=>s.Contains("Missing"))});
                yield return .44f*(i+1)/paths.Length;
            }
            x.Wire(prefs);
            phase="Content / 内容校验";
            var token=cancel.Token;
            var files=refresh.Select(f=>(file:f,path:Path.GetFullPath(f.path))).ToArray();
            var hashTask=Task.Run(()=>Parallel.ForEach(files,new ParallelOptions {CancellationToken=token,MaxDegreeOfParallelism=3},pair=>
            {
                var f=pair.file;
                try
                {
                    using(var h=SHA256.Create())
                    using(var input=File.OpenRead(pair.path))
                        f.hash=BitConverter.ToString(h.ComputeHash(input)).Replace("-","");
                    if((f.Ext=="mat" || f.Ext=="prefab") && f.size<16000000)
                    {
                        string s=File.ReadAllText(pair.path);
                        if(s.StartsWith("%YAML"))
                        {
                            string normalized=System.Text.RegularExpressions.Regex.Replace(s,@"(?m)^\s*m_Name:.*$|(?<=fileID: )-?\d+|(?<=&)-?\d+","");
                            using(var h=SHA256.Create()) f.signature=Convert.ToBase64String(h.ComputeHash(System.Text.Encoding.UTF8.GetBytes(normalized)));
                        }
                    }
                }
                catch(Exception e) { f.warnings.Add(e.Message); f.failed=true; }
            }),token);
            waiting=true; while(!hashTask.IsCompleted) yield return .45f; waiting=false;
            hashTask.GetAwaiter().GetResult();
            foreach(var r in x.rows.Where(r=>r.f.failed)) { r.incomplete=true; r.issues=r.f.warnings.ToList(); x.Gap("Incomplete · "+r.Path); }
            phase="Roots / 入口与扩展";
            Roots(x,o);
            foreach(var _ in Modules.Apply(x,o)) yield return .5f;
            var resolver=new Resolver(x,o);
            phase="References / 解析引用";
            if(x.mode==Depth.Deep)
                foreach(float n in resolver.Read()) yield return .51f+.22f*n;
            phase="Reports / 记录与构建";
            Reports.Merge(x,resolver);
            phase="Reachability / 依赖与孤立组";
            x.Wire(prefs);
            foreach(var r in x.rows.Where(r=>r.hardLock && r.state==Usage.Candidate)) r.Hint(Usage.Protected,"Reserved / 受保护类型");
            foreach(var n in Graph.Analyze(x,o)) yield return .74f+.24f*n;
            if(x.key!=Key(o))
            {
                x.Gap("Settings changed / 配置已变化");
                ReferenceClasses.Classify(x);
            }
            if(old!=null) Graph.Compare(x,old);
            yield return 1;
        }

        static void Roots(Index x,Options o)
        {
            var enabled=new HashSet<string>(EditorBuildSettings.scenes.Where(s=>s.enabled).Select(s=>s.path));
            foreach(var p in enabled) if(!x.paths.ContainsKey(p)) x.Gap("Missing build scene · "+p);
            foreach(var root in Text.Split(o.roots)) if(!x.paths.ContainsKey(root) && !AssetDatabase.IsValidFolder(root)) x.Gap("Missing root · "+root);
            foreach(var r in x.rows)
            {
                var p=r.Path;
                if(r.f.Code || r.f.IsEditor || r.f.Ext=="unity" || r.f.Ext=="shader" || r.f.Ext=="compute" ||
                    r.f.Ext=="shadergraph" || r.f.Ext=="bytes" || r.f.Ext=="bundle" || r.f.Ext=="asmdef" ||
                    Text.Under(p,o.protectedPaths) || Text.Under(p,o.exclude) || r.mark.keep) r.hardLock=true;
                if(Text.At(p,"Assets/AssetAnalyzer")) {r.hardLock=true;r.Hint(Usage.Protected,"Asset Analyzer");}
                if(r.f.Code) r.Hint(r.f.IsEditor?Usage.Editor:Usage.Protected,"Code / 代码");
                if(r.f.IsEditor) r.Hint(Usage.Editor,"Editor");
                if(r.f.Ext=="unity" || Text.Under(p,o.history)) r.Hint(Usage.Historic,"Other scenes / 历史入口");
                if(enabled.Contains(p) || (r.f.Ext=="unity" && o.allScenes)) r.Hint(Usage.Root,"Scene / 场景");
                if(Text.Under(p,o.roots)) r.Hint(Usage.Root,"Custom root / 指定入口");
                if(r.mark.keep || Text.Under(p,o.protectedPaths) || Text.Under(p,o.exclude)) r.Hint(Usage.Protected,"Keep / 保护");
                if(p.Contains("/Resources/") || p.StartsWith("Assets/StreamingAssets/"))
                {
                    bool use=p.Contains("/Resources/")?o.includeResources:o.streaming;
                    r.hardLock=true; r.Hint(use?Usage.Collected:Usage.Unknown,p.Contains("/Resources/")?"Resources":"StreamingAssets");
                }
                if(!string.IsNullOrEmpty(r.f.bundle))
                {
                    r.bundles.Add(r.f.bundle); r.Hint(o.nativeBundles?Usage.Collected:Usage.Unknown,"AssetBundle · "+r.f.bundle);
                }
                foreach(var s in o.scopes)
                    if(Text.Under(p,s.roots)) { r.Hint(Usage.Root,s.Label); r.scopes.Add(s.Label); }
            }
            foreach(var g in x.rows.GroupBy(r=>r.Path,StringComparer.OrdinalIgnoreCase).Where(g=>g.Count()>1))
                foreach(var r in g) {r.Warn("Case conflict / 大小写冲突"); r.incomplete=true; }
            foreach(var r in x.rows.Where(r=>r.Path.Length>200)) r.Warn("Long path / 长路径");
            foreach(var g in x.rows.GroupBy(r=>r.f.Name,StringComparer.OrdinalIgnoreCase)) foreach(var r in g) r.sameName=g.Count();
            if(x.ids.Count!=x.rows.Count) x.Gap("Duplicate GUID / GUID 冲突");
            foreach(var s in o.scopes)
                foreach(var p in Text.Split(s.roots)) if(!x.paths.ContainsKey(p) && !AssetDatabase.IsValidFolder(p)) x.Gap("Missing scope · "+p);
            if(!x.rows.Any(r=>r.state==Usage.Root || r.evidence.Contains("Scene / 场景"))) x.Gap("No active roots / 没有有效入口");
        }
    }
}
