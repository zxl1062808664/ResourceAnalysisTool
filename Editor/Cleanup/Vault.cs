using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Zxl.AssetAnalyzer
{
    [Serializable] internal class Backup
    {
        public string batch, action;
        public List<Item> files=new List<Item>();
        [Serializable] internal class Item { public string path, guid, before, meta, after; }
    }

    internal static class Vault
    {
        internal const string Base="AssetAnalyzerBackups~/";
        internal static string[] Batches()=>Directory.Exists(Base)?Directory.GetDirectories(Base)
            .Where(d=>File.Exists(Path.Combine(d,"manifest.json"))).OrderByDescending(d=>d).ToArray():Array.Empty<string>();
        static string Hash(string p)
        {
            using(var s=File.OpenRead(p))
            using(var h=SHA256.Create()) return BitConverter.ToString(h.ComputeHash(s)).Replace("-","");
        }
        static void Check(bool yes,string why)
        {
            if(!yes) throw new InvalidOperationException(why);
        }
        // Treat local manifests as untrusted. No traversal, links, absolute names or alternate streams.
        static string Safe(string root,string p)
        {
            Check(!Path.IsPathRooted(p) && !p.Contains(":") && !p.Contains("\\") &&
                !p.Split('/').Any(k=>k=="." || k==".." || k.Trim()!=k || k.EndsWith(".") || k.Length==0),"Unsafe path · "+p);
            var full=Path.GetFullPath(Path.Combine(root,p));
            var project=Path.GetFullPath(".").TrimEnd(Path.DirectorySeparatorChar)+Path.DirectorySeparatorChar;
            Check(full.StartsWith(project,StringComparison.Ordinal),"Outside project");
            for(string a=full; a!=null && a.Length>=project.Length; a=Path.GetDirectoryName(a))
                if(File.Exists(a)||Directory.Exists(a)) Check((File.GetAttributes(a)&FileAttributes.ReparsePoint)==0,"Link · "+a);
            return full;
        }
        static string Asset(string p)
        {
            Check(p.StartsWith("Assets/",StringComparison.Ordinal) && !p.EndsWith(".meta",StringComparison.OrdinalIgnoreCase),"Asset path? "+p);
            return Safe(".",p);
        }
        static void CanEdit()
        {
            Check(!EditorApplication.isPlayingOrWillChangePlaymode && !EditorApplication.isCompiling && !EditorApplication.isUpdating,"Editor busy");
            Check(UnityEditor.SceneManagement.PrefabStageUtility.GetCurrentPrefabStage()==null,"Exit Prefab Mode / 请关闭预制体编辑");
            for(int i=0;i<SceneManager.sceneCount;i++) Check(!SceneManager.GetSceneAt(i).isDirty,"Unsaved scene / 场景尚未保存");
            Check(!Resources.FindObjectsOfTypeAll<UnityEngine.Object>().Any(a=>a && EditorUtility.IsPersistent(a) && EditorUtility.IsDirty(a)
                && AssetDatabase.GetAssetPath(a).StartsWith("Assets/")),"Unsaved assets / 存在未保存的资源");
        }
        static void Validate(Index x,Options opt)
        {
            CanEdit();
            Check(!x.limited && opt.inspectObjects && x.mode==Depth.Deep,"Need complete deep scan / 需要覆盖完整的深度扫描");
            Check(Scan.Current(x,opt),"Stale index / 资源或设置已变化，请重新扫描");
        }
        internal static string Block(Index x,ICollection<Row> rows)
        {
            if(x==null || x.mode!=Depth.Deep || x.limited) return "Deep scan required / 请完成深度扫描并处理覆盖缺口";
            if(rows.Count==0) return "Empty / 未选择";
            var set=new HashSet<Row>(rows);
            foreach(var r in rows)
            {
                if(r.DynamicRisk || r.f.failed || !r.Candidate || r.hardLock || r.incomplete || r.mark.keep || r.missing>0 || string.IsNullOrEmpty(r.f.hash))
                    return "Protected / 不允许隔离 · "+r.Path;
                var ext=r.prev.FirstOrDefault(n=>!set.Contains(n));
                if(ext!=null) return "External reference / 外部引用 · "+ext.Path+" → "+r.Path;
            }
            return null;
        }
        static Backup Start(string action,IEnumerable<Row> rows)
        {
            var b=new Backup{batch=Store.Stamp,action=action};
            string folder=Safe(".",Base+b.batch);
            Check(!Directory.Exists(folder),"Batch exists"); Directory.CreateDirectory(folder);
            foreach(var r in rows)
            {
                string file=Asset(r.Path),dest=Safe(folder,r.Path);
                Safe(".",r.Path+".meta");
                Check(File.Exists(file+".meta") && Hash(file)==r.f.hash && AssetDatabase.AssetPathToGUID(r.Path)==r.f.id,"Changed · "+r.Path);
                Directory.CreateDirectory(Path.GetDirectoryName(dest));
                File.Copy(file,dest); File.Copy(file+".meta",dest+".meta");
                var item=new Backup.Item{path=r.Path,guid=r.f.id,before=r.f.hash,meta=Hash(file+".meta")};
                Check(Hash(dest)==item.before && Hash(dest+".meta")==item.meta,"Backup failed");
                b.files.Add(item);
            }
            Save(b); return b;
        }
        internal static Backup Read(string folder)
        {
            string name=Path.GetFileName(folder);
            Check(Regex.IsMatch(name,@"^\d{8}-\d{6}-\d{7}$"),"Invalid batch");
            var b=Store.Read<Backup>(Safe(".",Base+name+"/manifest.json"));
            Check(b!=null && b.batch==name && (b.action=="isolate" || b.action=="replace"),"Invalid manifest");
            return b;
        }
        static void Save(Backup b)=>Store.Write(Safe(".",Base+b.batch+"/manifest.json"),b);
        static void Log(string s)=>File.AppendAllText(Safe(".",Base+"activity.log"),DateTime.UtcNow.ToString("o")+"  "+s+"\n");
        static void RestoreOne(Backup b,Backup.Item f)
        {
            var file=Asset(f.path); Safe(".",f.path+".meta");
            var src=Safe(".",Base+b.batch+"/"+f.path); Safe(".",Base+b.batch+"/"+f.path+".meta");
            Check(Hash(src)==f.before && Hash(src+".meta")==f.meta,"Backup corrupted · "+f.path);
            string other=AssetDatabase.GUIDToAssetPath(f.guid);
            Check(string.IsNullOrEmpty(other)||other==f.path,"GUID collision · "+other);
            bool replace=b.action=="replace";
            if(File.Exists(file))
            {
                string current=Hash(file);
                Check(current==f.before || (replace && current==f.after),"Path conflict · "+f.path);
            }
            if(File.Exists(file+".meta")) Check(Hash(file+".meta")==f.meta,"Meta conflict · "+f.path);
            Directory.CreateDirectory(Path.GetDirectoryName(file));
            if(!File.Exists(file) || (replace && Hash(file)!=f.before)) File.Copy(src,file,replace);
            if(!File.Exists(file+".meta")) File.Copy(src+".meta",file+".meta");
            Log("restore "+b.batch+" "+f.path);
        }
        internal static void Restore(Backup b,IEnumerable<Backup.Item> files)
        {
            CanEdit();
            try { foreach(var item in files) RestoreOne(b,item); }
            finally { AssetDatabase.Refresh(); }
        }

        static void Transaction(Backup b,Action<Backup.Item> change)
        {
            var started=new List<Backup.Item>();
            try
            {
                foreach(var item in b.files)
                {
                    var p=Asset(item.path);
                    Check(Hash(p)==item.before && Hash(p+".meta")==item.meta,"Changed · "+item.path);
                    started.Add(item); change(item); Log(b.action+" "+b.batch+" "+item.path);
                }
            }
            catch
            {
                foreach(var f in started) try {RestoreOne(b,f);} catch(Exception ex){Debug.LogError(ex.Message);}
                throw;
            }
            finally {AssetDatabase.Refresh();}
        }
        internal static void Isolate(Index x,Options o,ICollection<Row> rows)
        {
            Validate(x,o); var why=Block(x,rows); Check(why==null,why);
            // External package references may not be represented in an Assets-only index.
            var paths=new HashSet<string>(rows.Select(r=>r.Path));
            foreach(string p in AssetDatabase.GetAllAssetPaths().Where(p=>p.StartsWith("Packages/") && !AssetDatabase.IsValidFolder(p)))
                Check(!AssetDatabase.GetDependencies(p,false).Any(paths.Contains),"Package reference · "+p);
            var backup=Start("isolate",rows);
            Transaction(backup,item=>{var file=Asset(item.path); File.Delete(file); File.Delete(file+".meta");});
        }

        // Retain the batch manifest and audit trail. Only exact backed-up files can be purged.
        internal static void Purge(Backup b)
        {
            CanEdit();
            Check(b.action=="isolate","Replacement backups are retained");
            foreach(var f in b.files)
            {
                var dest=Asset(f.path);
                Check(!File.Exists(dest) && !File.Exists(dest+".meta") && string.IsNullOrEmpty(AssetDatabase.GUIDToAssetPath(f.guid)),"Already restored · "+f.path);
                var src=Safe(".",Base+b.batch+"/"+f.path); Safe(".",Base+b.batch+"/"+f.path+".meta");
                Check(Hash(src)==f.before && Hash(src+".meta")==f.meta,"Modified backup · "+f.path);
            }
            foreach(var f in b.files)
            {
                string src=Safe(".",Base+b.batch+"/"+f.path);
                File.Delete(src); File.Delete(src+".meta"); Log("purge "+b.batch+" "+f.path);
            }
            File.Move(Safe(".",Base+b.batch+"/manifest.json"),Safe(".",Base+b.batch+"/purged.json"));
        }

        static string ImportSettings(Row r)=>Regex.Replace(File.ReadAllText(Asset(r.Path)+".meta"),@"(?m)^(guid|timeCreated):.*$","").Trim();
        static string LocalIds(Row r)
        {
            return string.Join("|",AssetDatabase.LoadAllAssetsAtPath(r.Path).Where(obj=>obj).Select(obj=>{
                AssetDatabase.TryGetGUIDAndLocalFileIdentifier(obj,out string id,out long key);
                return obj.GetType().FullName+"/"+key;
            }).OrderBy(s=>s));
        }
        // Only change serialized GUID fields. Never rewrite arbitrary code, paths, binary or open scene files.
        internal static Dictionary<Row,string> Preview(Index x,Row keep,IEnumerable<Row> from)
        {
            var changes=new Dictionary<Row,string>();
            Check(keep!=null && keep.Duplicate,"Select an exact duplicate as destination / 请选择保留项");
            foreach(var old in from.Where(r=>r!=keep))
            {
                Check(old.f.hash!=null && !old.hardLock && !old.mark.keep && !old.incomplete && old.f.hash==keep.f.hash && old.f.type==keep.f.type &&
                    old.f.Ext==keep.f.Ext && ImportSettings(old)==ImportSettings(keep) && LocalIds(old)==LocalIds(keep),
                    "Incompatible importer or sub-assets / 导入配置或子资源不匹配 · "+old.Path);
                foreach(var use in old.prev)
                {
                    if(!use.f.deps.Contains(old.Path)) continue;
                    Check(!use.hardLock && !use.mark.keep && !use.incomplete && use!=keep && use.missing==0 &&
                        new[]{"asset","mat","prefab","anim","controller","overridecontroller"}.Contains(use.f.Ext),"Unsafe owner · "+use.Path);
                    if(!changes.TryGetValue(use,out string s)) s=File.ReadAllText(Asset(use.Path));
                    Check(s.StartsWith("%YAML"),"Binary owner · "+use.Path);
                    string replaced=Regex.Replace(s,@"(?<=guid: )"+Regex.Escape(old.f.id)+@"(?=[,} \r\n])",keep.f.id);
                    Check(s!=replaced,"Unresolved · "+use.Path); changes[use]=replaced;
                }
            }
            Check(changes.Count>0,"No compatible serialized references / 没有可替换的序列化引用");
            return changes;
        }
        internal static void Replace(Index x,Options o,Row keep,List<Row> originals,Dictionary<Row,string> preview)
        {
            Validate(x,o); var changes=Preview(x,keep,originals);
            Check(changes.Count==preview.Count && changes.All(p=>preview.TryGetValue(p.Key,out var s) && s==p.Value),"Preview stale");
            var b=Start("replace",changes.Keys);
            Transaction(b,item=>{
                string file=Asset(item.path);
                string temp=Safe(".",Base+b.batch+"/stage-"+item.guid);
                File.WriteAllText(temp,changes[x.paths[item.path]]);
                item.after=Hash(temp); Save(b);
                File.Replace(temp,file,null);
            });
        }
    }
}
