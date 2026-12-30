using System;
using System.Linq;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEngine;
using UnityEditor.PackageManager;

namespace Zxl.AssetAnalyzer
{
    public interface IAssetAnalyzerExtension
    {
        // Paths are relative to the project. A root includes all transitive dependencies.
        void Collect(Action<string,string> root, Action<string,string> dependency, Action<string> incomplete);
    }
    internal sealed class Module
    {
        internal string name,version;
        internal bool installed;
        internal Mode mode;
        internal bool Enabled => installed && mode!=Mode.Off;
    }
    internal static class Modules
    {
        internal static Module[] Detect(Options o)
        {
            var packages=UnityEditor.PackageManager.PackageInfo.GetAllRegisteredPackages();
            var assemblies=AppDomain.CurrentDomain.GetAssemblies();
            Module Make(string title,string id,string type,Mode mode)
            {
                var package=packages.FirstOrDefault(p=>p.name==id);
                bool exists=assemblies.Any(a=>a.GetType(type,false)!=null);
                return new Module {name=title,mode=mode,installed=package!=null || exists,version=package?.version??(exists?"Assembly":"—")};
            }
            return new[]{
                Make("YooAsset","com.tuyoogame.yooasset","YooAsset.YooAssets",o.yoo),
                Make("HybridCLR","com.code-philosophy.hybridclr","HybridCLR.Editor.Settings.HybridCLRSettings",o.hybrid),
                Make("Addressables","com.unity.addressables","UnityEngine.AddressableAssets.Addressables",o.addressables)
            };
        }
        static object Field(object obj,string key)
        {
            if(obj==null) return null;
            Type type=obj.GetType();
            return type.GetField(key)?.GetValue(obj) ?? type.GetProperty(key)?.GetValue(obj);
        }
        static IEnumerable<object> Items(object obj,string name)
        {
            return (Field(obj,name) as IEnumerable)?.Cast<object>() ?? Enumerable.Empty<object>();
        }
        static string Str(object obj,string key) => Field(obj,key)?.ToString()??"";
        static void Yoo(Index x)
        {
            var ids=AssetDatabase.FindAssets("t:AssetBundleCollectorSetting",new[]{"Assets"});
            if(ids.Length==0) x.Gap("YooAsset · collector settings unavailable / 找不到收集配置");
            foreach(string id in ids)
            {
                var setting=AssetDatabase.LoadMainAssetAtPath(AssetDatabase.GUIDToAssetPath(id));
                var method=setting.GetType().GetMethod("BeginCollect",new[]{typeof(string),typeof(bool),typeof(bool)})??
                    setting.GetType().GetMethod("GetPackageAssets",new[]{typeof(bool),typeof(bool),typeof(string)});
                if(method==null || Field(setting,"Packages")==null) { x.Gap("Unsupported YooAsset collector API"); continue; }
                foreach(var package in Items(setting,"Packages"))
                {
                    string name=Str(package,"PackageName");
                    var paths=Items(package,"Groups").SelectMany(g=>Items(g,"Collectors")
                        .Select(c=>new {group=Str(g,"GroupName"),path=Str(c,"CollectPath"),filter=Str(c,"FilterRuleName"),pack=Str(c,"PackRuleName")}))
                        .OrderByDescending(c=>c.path.Length).ToList();
                    foreach(var c in paths) x.notices.Add("YooAsset · "+name+"/"+c.group+" · "+c.path+" · "+c.filter+" · "+c.pack);
                    var data=method.Invoke(setting,method.Name=="BeginCollect"?new object[]{name,false,false}:new object[]{false,false,name});
                    if(Field(data,"CollectAssets")==null) x.Gap("Missing CollectAssets · "+name);
                    foreach(var item in Items(data,"CollectAssets"))
                    {
                        string p=Str(Field(item,"AssetInfo"),"AssetPath");
                        if(!x.paths.TryGetValue(p,out var r)) {x.Gap("YooAsset · "+p); continue;}
                        var c=paths.FirstOrDefault(a=>Text.At(p,a.path));
                        r.group=c?.group; r.collector=c?.path; r.package=name; r.address=Str(item,"Address");
                        r.tags=string.Join(",",Items(item,"AssetTags"));
                        string b=Str(item,"BundleName"); if(b!="" && !r.bundles.Contains(b)) r.bundles.Add(b);
                        r.Hint(Usage.Collected,"YooAsset · "+name+"/"+r.group+" · "+Str(item,"CollectorType")+" · "+r.address);
                    }
                }
            }
        }
        static void Addressables(Index x)
        {
            var ids=AssetDatabase.FindAssets("t:AddressableAssetGroup",new[]{"Assets"});
            if(ids.Length==0) x.Gap("Addressables · groups unavailable / 找不到分组");
            foreach(string id in ids)
            {
                var group=AssetDatabase.LoadMainAssetAtPath(AssetDatabase.GUIDToAssetPath(id));
                if(!group || Field(group,"entries")==null) { x.Gap("Addressables API · "+id); continue; }
                foreach(var entry in Items(group,"entries"))
                {
                    string path=AssetDatabase.GUIDToAssetPath(Str(entry,"guid"));
                    if(string.IsNullOrEmpty(path)) { x.Gap("Missing Addressable · "+Str(entry,"address")); continue; }
                    foreach(var r in x.rows.Where(v=>Text.At(v.Path,path)))
                    {
                        string addr=Str(entry,"address")+r.Path.Substring(path.Length);
                        r.package="Addressables"; r.group=group.name; r.address=addr;
                        r.tags=string.Join(",",Items(entry,"labels"));
                        r.Hint(Usage.Collected,"Addressables · "+group.name+"/"+addr+" · "+r.tags);
                    }
                }
            }
        }
        static void Hybrid(Index x)
        {
            const string file="ProjectSettings/HybridCLRSettings.asset";
            if(!File.Exists(file)) { x.Gap("HybridCLR · missing settings"); return; }
            var names=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
            string category="";
            foreach(var line in File.ReadLines(file))
            {
                string v=line.Trim();
                if(!v.StartsWith("-"))
                {
                    category=v.StartsWith("patchAOTAssemblies:")?"AOT":Regex.IsMatch(v,@"^(hotUpdateAssemblyDefinitions|hotUpdateAssemblies|preserveHotUpdateAssemblies):")?"Hot update":"";
                    continue;
                }
                if(category=="") continue;
                var m=Regex.Match(v,@"guid:\s*([a-f0-9]{32})");
                if(m.Success)
                {
                    string p=AssetDatabase.GUIDToAssetPath(m.Groups[1].Value);
                    if(!File.Exists(p)) {x.Gap("HybridCLR asmdef · "+p); continue;}
                    v=Regex.Match(File.ReadAllText(p),"\"name\"\\s*:\\s*\"([^\"]+)\"").Groups[1].Value;
                }
                else v=v.TrimStart('-',' ','\'','"').TrimEnd('\'','"');
                v=Regex.Replace(v,@"\.dll$","",RegexOptions.IgnoreCase);
                if(v!="") names[v]=category;
            }
            foreach(var n in names) x.notices.Add("HybridCLR · "+n.Value+" · "+n.Key);
            foreach(var r in x.rows)
            {
                string name=Regex.Replace(r.f.Name,@"(\.dll)?(\.bytes|\.dll|\.pdb|\.asmdef)$","",RegexOptions.IgnoreCase);
                if(r.f.Ext=="cs") name=Path.GetFileNameWithoutExtension(UnityEditor.Compilation.CompilationPipeline.GetAssemblyNameFromScriptPath(r.Path))??"";
                if(names.TryGetValue(name,out string kind) || r.f.Name.ToLowerInvariant().Contains(".dll."))
                {
                    r.assembly=name; r.hardLock=true; r.Hint(Usage.Protected,"HybridCLR · "+kind+" · "+name);
                }
            }
        }
        internal static IEnumerable<int> Apply(Index x,Options o)
        {
            foreach(var m in Detect(o))
            {
                x.notices.Add(m.name+" · "+m.version+" · "+m.mode);
                if(m.mode==Mode.On && !m.installed || m.installed && m.mode==Mode.Off) x.Gap(m.name+" · disabled or missing / 未覆盖");
                if(!m.Enabled) continue;
                try
                {
                    if(m.name=="YooAsset") Yoo(x);
                    else if(m.name=="HybridCLR") Hybrid(x);
                    else Addressables(x);
                }
                catch(Exception e) { x.Gap(m.name+" · "+e.GetBaseException().Message); }
                yield return 0;
            }
            if(!o.custom)
            {
                x.skippedRules=o.rules.Any(r=>!string.IsNullOrWhiteSpace(r.method) || !string.IsNullOrWhiteSpace(r.pattern)) ||
                    TypeCache.GetTypesDerivedFrom<IAssetAnalyzerExtension>().Any(t=>!t.IsAbstract && !t.IsInterface);
                yield break;
            }
            foreach(var t in TypeCache.GetTypesDerivedFrom<IAssetAnalyzerExtension>())
            {
                if(t.IsAbstract || t.IsInterface) continue;
                try
                {
                    ((IAssetAnalyzerExtension)Activator.CreateInstance(t)).Collect(
                        (p,s)=>{ if(x.paths.TryGetValue(p,out var r)) r.Hint(Usage.Root,s); else x.Gap("Extension · "+p); },
                        (p,q)=>{ if(x.paths.TryGetValue(p,out var r) && x.paths.ContainsKey(q)) r.outgoing.Add(q); else x.Gap("Extension · "+p+" → "+q); },x.Gap);
                }
                catch(Exception e) { x.Gap(t.Name+" · "+e.GetBaseException().Message); }
                yield return 0;
            }
        }
    }
}
