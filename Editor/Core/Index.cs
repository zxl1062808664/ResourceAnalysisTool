using System;
using System.Collections.Generic;
using System.Linq;
using System.IO;
using UnityEngine;

namespace Zxl.AssetAnalyzer
{
    internal enum Mode { Auto, On, Off }
    internal enum Depth { Quick, Full, Deep }
    internal enum Usage { Candidate, Historic, Editor, Unknown, Possible, Collected, Dynamic, Indirect, Root, Observed, Loaded, Protected }

    [Serializable] internal class Rule
    {
        public string method = "", directory = "", extension = "", pattern = "", type = "";
        public int argument;
    }
    [Serializable] internal class Scope
    {
        public string region = "", platform = "", roots = "", field = "";
        public string Label => (region + "/" + platform).Trim('/');
    }
    [Serializable] internal class Options
    {
        public Mode yoo, hybrid, addressables;
        public bool allScenes, includeResources = true, scripts = true, configs = true, nativeBundles = true,
            streaming = true, custom = true, similarity = true, inspectObjects = true, watch = true,
            sampleNative = true, preflight, recordPlay;
        public string platform = "Active", roots = "", exclude = "", protectedPaths = "Assets/Plugins;Assets/Editor",
            history = "", extensions = "json;txt;xml;csv;yaml;yml;tsv;ini;bytes";
        public int budgetMs = 10, maxTextMB = 12, largeTexture = 2048, highTriangles = 60000;
        public List<Rule> rules = new List<Rule>();
        public List<Scope> scopes = new List<Scope>();
    }

    [Serializable] internal class Mark
    {
        public string id, note;
        public bool favorite, keep;
    }
    [Serializable] internal class Preset
    {
        public string name, query, layout, folder;
        public List<string> selection = new List<string>();
    }
    [Serializable] internal class Preferences
    {
        public Options options = new Options();
        public DisplayOptions display = new DisplayOptions();
        internal void NormalizeDisplay()
        {
            if(display==null || (display.thumbnails==0 && display.requests==0)) display=new DisplayOptions();
            display.Normalize();
        }
        public bool english;
        public string layout, query = "";
        public List<Mark> marks = new List<Mark>();
        public List<Preset> presets = new List<Preset>();
    }
    [Serializable] internal class FileInfoRow
    {
        public string id, path, type, hash, signature, format, shader, audioMode, textureHash, bundle, artifactKey;
        public long size, modified, created, metaTime, imported = -1, memory = -1, gpu = -1, native = -1,
            pixels = -1, saving = -1, triangles = -1, bitrate = -1;
        public int width = -1, height = -1, sourceW = -1, sourceH = -1, vertices = -1, materials = -1,
            bones = -1, channels = -1, hz = -1, nodes = -1, components = -1, levels = -1, textures = -1;
        public double duration = -1, fps = -1, transparent = -1;
        public bool readable, mip, alpha, failed;
        public List<string> deps = new List<string>(), warnings = new List<string>();
        public string Name => Path.GetFileName(path);
        public string Ext => Path.GetExtension(path).TrimStart('.').ToLowerInvariant();
        public string Dir => Path.GetDirectoryName(path)?.Replace('\\','/') ?? "";
        public bool IsEditor => path.IndexOf("/Editor/",StringComparison.OrdinalIgnoreCase) >= 0;
        public bool Code => Text.IsCode(Ext);
    }

    [Serializable] internal sealed class Row
    {
        public FileInfoRow f;
        public Usage state;
        public ReferenceFacts referenceFacts;
        public string category=ReferenceClasses.Unknown;
        public long potential;
        public bool Strict=>category==ReferenceClasses.Strict;
        public string parent, address, package, group, tags, collector, assembly, change, last, first;
        public int indirect, depth = -1, island, copies, similar, sameName, loads, failures, observations, missing;
        public bool cycle, partial, hardLock, incomplete;
        public bool DynamicRisk => issues.Any(i=>i.StartsWith("Dynamic ·") || i.StartsWith("Remote config"));
        public long depSize, depMemory = -1, packed = -1, device = -1;
        public List<string> evidence = new List<string>(), issues = new List<string>(),
            scopes = new List<string>(), bundles = new List<string>(), outgoing = new List<string>();
        [NonSerialized] public List<Row> next = new List<Row>(), prev = new List<Row>();
        [NonSerialized] internal HashSet<string> possibleLinks;
        [NonSerialized] public Mark mark;
        public bool Candidate => state == Usage.Candidate && !hardLock && !incomplete;
        public bool Duplicate => copies > 1;
        public string Path => f.path;
        public int Risk => hardLock || incomplete || state == Usage.Unknown ? 3 : !Candidate ? 2 : prev.Count > 0 || issues.Count > 0 ? 1 : 0;
        public void Note(string s) { if (!evidence.Contains(s)) evidence.Add(s); }
        public void Warn(string s) { if (!issues.Contains(s)) issues.Add(s); }
        public void Hint(Usage usage,string proof)
        {
            referenceFacts|=ReferenceClasses.Signal(usage);
            if ((int)state < (int)usage) state = usage;
            Note(proof);
        }
    }
    [Serializable] internal class BundleData
    {
        public string name, source;
        public long bytes = -1;
        public List<string> assets = new List<string>(), dependencies = new List<string>();
    }
    [Serializable] internal class BuildData
    {
        public string source, date;
        public List<BundleData> bundles = new List<BundleData>();
        public List<Part> parts = new List<Part>();
        [Serializable] internal class Part { public string path; public long bytes; }
    }

    [Serializable] internal sealed class Index
    {
        public const int Schema = 3;
        public int schema = Schema;
        public string date, key, inspectionKey, target;
        public Depth mode;
        public ReferenceCoverage referenceCoverage;
        public bool skippedRules;
        public bool limited;
        public List<string> notices = new List<string>(), gaps = new List<string>(), removed = new List<string>();
        public List<Row> rows = new List<Row>();
        public List<BundleData> bundles = new List<BundleData>();
        [NonSerialized] public Dictionary<string,Row> paths, ids;
        public void Gap(string msg) { limited = true; if (!gaps.Contains(msg)) gaps.Add(msg); }
        public void Wire(Preferences prefs)
        {
            paths = rows.ToDictionary(x=>x.Path,StringComparer.Ordinal);
            ids = rows.GroupBy(x=>x.f.id).ToDictionary(g=>g.Key,g=>g.First());
            var marks = prefs.marks.GroupBy(m=>m.id).ToDictionary(g=>g.Key,g=>g.First());
            foreach (var r in rows)
            {
                r.next = new List<Row>(); r.prev = new List<Row>();
                if (!marks.TryGetValue(r.f.id,out r.mark)) r.mark = new Mark { id=r.f.id };
            }
            foreach(var r in rows)
                foreach(string p in r.f.deps.Concat(r.outgoing).Distinct())
                    if(p != r.Path && paths.TryGetValue(p,out var to)) { r.next.Add(to); to.prev.Add(r); }
        }
    }

    internal static class Store
    {
        internal const string Base = "Library/AssetAnalyzer/", Cache = Base+"index.json",
            Config = "UserSettings/AssetAnalyzer.json", History = Base+"History/",
            Traces = Base+"Traces/", Builds = Base+"Builds/";
        internal static string Stamp => DateTime.UtcNow.ToString("yyyyMMdd-HHmmss-fffffff");
        internal static T Read<T>(string p) where T:class
        {
            if (!File.Exists(p)) return null;
            return JsonUtility.FromJson<T>(File.ReadAllText(p));
        }
        internal static void Write(string p, object data)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(p)));
            string temp = p+"."+Guid.NewGuid().ToString("N")+".tmp";
            File.WriteAllText(temp,JsonUtility.ToJson(data, p != Cache));
            if (File.Exists(p)) File.Replace(temp,p,null);
            else File.Move(temp,p);
        }
        internal static string[] Files(string folder) => Directory.Exists(folder) ?
            Directory.GetFiles(folder,"*.json").OrderByDescending(p=>p).ToArray() : Array.Empty<string>();
        internal static Index Load(Preferences prefs, string p=Cache)
        {
            var x = Read<Index>(p);
            if (x == null || x.schema != Index.Schema) return null;
            x.Wire(prefs); return x;
        }
    }

    internal static class Text
    {
        internal static bool IsCode(string e) => new[]{"cs","dll","asmdef","asmref","rsp","pdb","js","boo","so","a","dylib"}.Contains(e);
        internal static bool At(string path,string folder) => !string.IsNullOrWhiteSpace(folder) &&
            (path.Equals(folder,StringComparison.OrdinalIgnoreCase) || path.StartsWith(folder.TrimEnd('/')+"/",StringComparison.OrdinalIgnoreCase));
        internal static string[] Split(string s) => (s??"").Split(new[]{';','\r','\n'},StringSplitOptions.RemoveEmptyEntries)
            .Select(v=>v.Trim().Replace('\\','/').TrimEnd('/')).Where(v=>v.Length>0).ToArray();
        internal static bool Under(string path,string roots) => Split(roots).Any(p=>At(path,p));
        static readonly string[] Units={"B","KB","MB","GB","TB"};
        internal static string Bytes(long n)
        {
            if(n<0) return "—";
            double d=n; int i=0;
            while (d>=1024 && i<4) { d/=1024; ++i; }
            return d.ToString(i==0?"0":"0.##")+" "+Units[i];
        }
        internal static string Date(long ticks) => ticks>0 ? new DateTime(ticks,DateTimeKind.Utc).ToLocalTime().ToString("yyyy-MM-dd HH:mm") : "—";
    }
}
