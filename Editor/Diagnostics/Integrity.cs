using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using UnityEditor;

namespace Zxl.AssetAnalyzer
{
    internal sealed class Integrity
    {
        readonly Index x;
        readonly Dictionary<string,HashSet<long>> subassets=new Dictionary<string,HashSet<long>>();
        static readonly Regex Link=new Regex(@"(?m)^\s*(?:-\s*)?([.\w]+):\s*\{fileID:\s*(-?\d+),\s*guid:\s*([a-fA-F0-9]{32})");
        static readonly Regex ClassLine=new Regex(@"(?m)^--- !u!(\d+) &[-\d]+");
        static readonly Regex Zero=new Regex(@"(?m)^\s*(m_Script|m_SourcePrefab|m_Shader):\s*\{fileID:\s*0\s*\}");
        internal Integrity(Index index) { x=index; }
        void Report(Row row,string problem)
        {
            if(row.issues.Contains(problem)) return;
            row.missing++;row.Warn(problem);
        }
        internal void Inspect(Row owner,string text)
        {
            if(!text.StartsWith("%YAML")) return;
            foreach(Match empty in Zero.Matches(text))
                Report(owner,"Missing "+empty.Groups[1].Value+" · "+empty.Index);
            foreach(Match field in Link.Matches(text))
            {
                string id=field.Groups[3].Value.ToLowerInvariant();
                if(id.StartsWith("0000000000000000"))continue;
                string key=field.Groups[1].Value;
                if(!x.ids.TryGetValue(id,out var file))
                {
                    if(string.IsNullOrEmpty(AssetDatabase.GUIDToAssetPath(id))) owner.Warn(key+" · "+id);
                    continue;
                }
                if(!long.TryParse(field.Groups[2].Value,out long local) || local==0) continue;
                if(!new[]{"png","tga","psd","jpg","jpeg","fbx","obj","mat","tif","wav","mp3","anim"}.Contains(file.f.Ext)) continue;
                if(!subassets.TryGetValue(id,out var ids))
                {
                    ids=new HashSet<long>();
                    foreach(var obj in AssetDatabase.LoadAllAssetsAtPath(file.Path))
                        if(obj && AssetDatabase.TryGetGUIDAndLocalFileIdentifier(obj,out string found,out long fid) && found==id) ids.Add(fid);
                    subassets.Add(id,ids);
                }
                if(ids.Count>0 && !ids.Contains(local))
                    Report(owner,"Missing sub-asset? / 请核对子资源 · "+key+" → "+file.Path+" #"+local);
            }
            if(owner.f.Ext=="prefab" || owner.f.Ext=="unity")
            {
                var types=ClassLine.Matches(text).Cast<Match>().Select(m=>m.Groups[1].Value).ToList();
                if(types.Contains("1001") && !text.Contains("m_SourcePrefab:")) owner.Warn("Check prefab source / 核对预制体源");
                if(owner.f.Ext=="unity")
                {
                    owner.f.nodes=types.Count(t=>t=="1");
                    owner.f.components=types.Count(t=>t!="1" && t!="1001");
                }
            }
        }
    }
}
