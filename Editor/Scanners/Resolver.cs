using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using UnityEditor;

namespace Zxl.AssetAnalyzer
{
    internal sealed class Resolver
    {
        readonly Index x;
        readonly Options o;
        readonly Dictionary<string,List<Row>> aliases=new Dictionary<string,List<Row>>(StringComparer.OrdinalIgnoreCase);
        readonly Dictionary<string,HashSet<string>> constants=new Dictionary<string,HashSet<string>>();
        readonly List<Rule> methods=new List<Rule>();
        readonly HashSet<string> extensions;
        readonly Dictionary<string,string> texts=new Dictionary<string,string>();
        readonly Integrity integrity;
        static readonly Regex Ref=new Regex(@"(?:guid|m_AssetGUID)\s*:\s*([a-f\d]{32})",RegexOptions.IgnoreCase);
        static readonly Regex CsString=new Regex(@"(?:@?""([^""\r\n]*)"")");
        static readonly Regex PathValue=new Regex(@"(?:Assets|Packages)/[^""'\r\n,;<>}\]]+\.[\w]+",RegexOptions.IgnoreCase);
        static readonly Regex Const=new Regex(@"\b(?:const|static\s+readonly)\s+string\s+(\w+)\s*=\s*([^;]+);");
        static readonly Regex Call=new Regex(@"(?<method>\b[\w.]+)\s*(?:<[\w.,<>\s]+>)?\s*\((?<arg>[^();]{0,2000})\)",RegexOptions.Compiled);
        static readonly Regex Quote=new Regex(@"[""']([^""'\r\n]{1,400})[""']");
        static readonly TimeSpan Timeout=TimeSpan.FromMilliseconds(150);
        internal Resolver(Index index,Options options)
        {
            x=index; o=options; integrity=new Integrity(x);
            extensions=new HashSet<string>(Text.Split(o.extensions),StringComparer.OrdinalIgnoreCase);
            foreach(var r in x.rows)
            {
                Add(r.Path,r); Add(r.f.id,r); Add(r.address,r); Add(r.f.Name,r);
                Add(Path.GetFileNameWithoutExtension(r.Path),r); Add(Stem(r.Path),r);
                int start=r.Path.IndexOf("/Resources/",StringComparison.OrdinalIgnoreCase);
                if(start>=0) Add(Stem(r.Path.Substring(start+11)),r);
                if(r.Path.StartsWith("Assets/StreamingAssets/")) Add(r.Path.Substring(23),r);
            }
            if(o.custom) methods.AddRange(o.rules.Where(a=>!string.IsNullOrWhiteSpace(a.method)));
            foreach(var name in new[]{"Resources.Load","Resources.LoadAsync","Resources.LoadAll","LoadScene","LoadSceneAsync",
                "LoadAsset","LoadAssetAsync","LoadAssetSync","LoadAllAssets","LoadFromFile","LoadFromFileAsync","LoadRawFileAsync",
                "InstantiateAsync","LoadAssetsAsync","Shader.Find","LoadResource","LoadSceneSync"})
                methods.Add(new Rule { method=name });
        }

        static string Stem(string path) => path.Substring(0,path.Length-Path.GetExtension(path).Length);
        void Add(string s,Row r)
        {
            if(string.IsNullOrWhiteSpace(s)) return;
            if(!aliases.TryGetValue(s,out var list)) aliases.Add(s,list=new List<Row>());
            if(!list.Contains(r)) list.Add(r);
        }
        internal IEnumerable<Row> Find(string value)
        {
            value=(value??"").Trim().Replace('\\','/');
            if(x.paths.TryGetValue(value,out Row path)) return new[]{path};
            if(aliases.TryGetValue(value,out var rows)) return rows;
            return Enumerable.Empty<Row>();
        }
        string Resolve(string expr)
        {
            var value="";
            foreach(string token in Regex.Split(expr.Trim(),@"\s*\+\s*"))
            {
                var s=token.Trim();
                var m=CsString.Match(s);
                if(m.Success && m.Value.Length==s.Length) value+=m.Groups[1].Value;
                else
                {
                    string key=Regex.Replace(s,@"\s+","").Split('.').Last();
                    if(!constants.TryGetValue(key,out var choices) || choices.Count!=1) return null;
                    value+=choices.First();
                }
            }
            return value;
        }
        void Link(Row source,Row target,string detail,Usage kind)
        {
            if(source==target) return;
            if(source!=null && !source.outgoing.Contains(target.Path))
            {
                source.outgoing.Add(target.Path);
                if(kind==Usage.Possible && !source.f.deps.Contains(target.Path))
                {
                    if(source.possibleLinks==null) source.possibleLinks=new HashSet<string>();
                    source.possibleLinks.Add(target.Path);
                }
            }
            if(kind!=Usage.Possible) source?.possibleLinks?.Remove(target.Path);
            target.Hint(source!=null && source.f.IsEditor ? Usage.Editor:kind,detail);
        }
        void Missing(Row source,string message)
        {
            if(source!=null) { if(!source.issues.Contains("Missing · "+message)) source.missing++; source.Warn("Missing · "+message); }
            else x.notices.Add("Missing · "+message);
        }

        void ParseGuids(string path,string s,Row source)
        {
            foreach(Match match in Ref.Matches(s))
            {
                string id=match.Groups[1].Value.ToLowerInvariant();
                if(id.StartsWith("0000000000000000")) continue;
                if(x.ids.TryGetValue(id,out var target))
                {
                    if(source==null) target.Hint(Usage.Root,path);
                    else if(source!=target && !source.f.deps.Contains(target.Path))
                    {
                        if(!source.outgoing.Contains(target.Path)) source.outgoing.Add(target.Path);
                        target.Note(path+" · GUID");
                    }
                }
                else if(string.IsNullOrEmpty(AssetDatabase.GUIDToAssetPath(id))) Missing(source,id);
            }
        }

        void Code(Row src,string s)
        {
            // Ignore definitions, which often contain a generated list of every asset.
            s=Const.Replace(s,"");
            foreach(Match c in Call.Matches(s))
            {
                string method=c.Groups["method"].Value;
                var rule=methods.FirstOrDefault(r=>method==r.method || method.EndsWith("."+r.method,StringComparison.Ordinal));
                if(rule==null) continue;
                var args=Regex.Split(c.Groups["arg"].Value,@",(?=(?:[^""]*""[^""]*"")*[^""]*$)");
                if(rule.argument<0 || rule.argument>=args.Length) continue;
                string value=Resolve(args[rule.argument]);
                string proof=src.Path+" · "+method+"("+args[rule.argument].Trim()+")";
                if(value==null)
                {
                    if(!src.f.IsEditor && !Regex.IsMatch(args[rule.argument],@"^\s*(?:string|Object|int|T|System\.String)\s+\w+"))
                    {
                        src.Warn("Dynamic · "+proof);
                        foreach(var literal in CsString.Matches(args[rule.argument]).Cast<Match>().Select(m=>m.Groups[1].Value).Where(l=>l.Length>3))
                            foreach(var r in x.rows.Where(r=>r.Path.Contains(literal))) r.Hint(Usage.Possible,proof);
                    }
                    continue;
                }
                string path=(string.IsNullOrWhiteSpace(rule.directory)?"":rule.directory.TrimEnd('/')+"/")+value;
                if(!string.IsNullOrEmpty(rule.extension) && !path.EndsWith(rule.extension,StringComparison.OrdinalIgnoreCase))
                    path+="."+rule.extension.TrimStart('.');
                var targets=Find(path).Where(r=>string.IsNullOrEmpty(rule.type) || r.f.type==rule.type).ToList();
                if(method.EndsWith("LoadAll"))
                    targets=x.rows.Where(r=>r.Path.Contains("/Resources/"+value.Trim('/')+(value.Length>0?"/":""))).ToList();
                if(targets.Count==0)
                {
                    if(method.EndsWith("Shader.Find")) src.Warn("Shader lookup · "+path);
                    else Missing(src,path);
                }
                foreach(var r in targets)
                {
                    Link(src,r,proof,targets.Count==1?Usage.Dynamic:Usage.Possible);
                    if((method.Contains("YooAsset") || method.Contains("Addressables")) && string.IsNullOrEmpty(r.package))
                        r.Warn("No collector / 未找到收集规则 · "+method);
                }
            }
            foreach(Match m in CsString.Matches(s))
            {
                string v=m.Groups[1].Value;
                if(v.Length<3) continue;
                foreach(var r in Find(v)) Link(src,r,src.Path+" · \""+v+"\"",Usage.Possible);
            }
        }

        void Config(Row src,string s,bool yaml)
        {
            string region="",platform="";
            foreach(string line in s.Split('\n'))
            {
                if(yaml && line.IndexOf("Assets/",StringComparison.OrdinalIgnoreCase)<0 && line.IndexOf("path",StringComparison.OrdinalIgnoreCase)<0 && line.IndexOf("address",StringComparison.OrdinalIgnoreCase)<0 && !line.Contains("http") && !line.Contains("region:") && !line.Contains("platform:")) continue;
                var field=Regex.Match(line,@"^\s*-?\s*[""']?([\w]+)[""']?\s*[:=]\s*[""']?([^""',\r\n]+)");
                string key=field.Groups[1].Value, value=field.Groups[2].Value.Trim();
                if(key.Equals("region",StringComparison.OrdinalIgnoreCase)) {region=value; platform="";}
                if(key.Equals("platform",StringComparison.OrdinalIgnoreCase)) platform=value;
                if(value.StartsWith("http",StringComparison.OrdinalIgnoreCase)) {src.Warn("Remote config / 远程配置 · "+key);continue;}
                IEnumerable<string> tokens=PathValue.Matches(line).Cast<Match>().Select(m=>m.Value.Trim());
                if(!yaml) tokens=tokens.Concat(Quote.Matches(line).Cast<Match>().Select(m=>m.Groups[1].Value))
                    .Concat(line.Split(',', ';','\t','<','>').Select(a=>a.Trim())).Append(value);
                else if(key.IndexOf("address",StringComparison.OrdinalIgnoreCase)>=0 || key.IndexOf("path",StringComparison.OrdinalIgnoreCase)>=0) tokens=tokens.Append(value);
                foreach(var token in tokens.Where(a=>a.Length>=3).Distinct())
                {
                    var found=Find(token).ToArray();
                    if(!found.Any() && token.StartsWith("Assets/") && !AssetDatabase.IsValidFolder(token)) Missing(src,token);
                    foreach(var r in found)
                    {
                        Link(src,r,src.Path+" · "+key+" → "+token,found.Length==1 && token.StartsWith("Assets/")?Usage.Dynamic:Usage.Possible);
                        if(region!="" || platform!="")
                        {
                            string label=(region+"/"+platform).Trim('/');
                            if(!r.scopes.Contains(label)) r.scopes.Add(label);
                        }
                        foreach(var scope in o.scopes.Where(g=>!string.IsNullOrEmpty(g.field) && g.field==key))
                            if(!r.scopes.Contains(scope.Label)) r.scopes.Add(scope.Label);
                    }
                }
            }
        }

        void Extra(Row src,string s)
        {
            if(!o.custom) return;
            foreach(var rule in o.rules.Where(a=>!string.IsNullOrWhiteSpace(a.pattern)))
                foreach(Match m in Regex.Matches(s,rule.pattern,RegexOptions.Multiline,Timeout))
                {
                    string v=m.Groups.Count>1?m.Groups[1].Value:m.Value;
                    string p=(rule.directory==""?"":rule.directory.TrimEnd('/')+"/")+v+rule.extension;
                    foreach(var r in Find(p)) Link(src,r,src.Path+" · "+p,Usage.Possible);
                }
        }

        internal IEnumerable<float> Read()
        {
            if(!o.scripts || !o.configs) x.Gap("Code or config disabled / 代码或配置分析已关闭");
            foreach(var path in Directory.GetFiles("ProjectSettings","*.asset"))
            {
                try { ParseGuids(path,File.ReadAllText(path),null); }
                catch(Exception e) { x.Gap(path+" · "+e.Message); }
                yield return 0;
            }
            var code=x.rows.Where(r=>r.f.Ext=="cs" && o.scripts && !Text.At(r.Path,"Assets/AssetAnalyzer")).ToList();
            foreach(var r in code)
            {
                try
                {
                    string cs=File.ReadAllText(r.Path);
                    texts[r.Path]=cs;
                    foreach(Match m in Const.Matches(cs))
                    {
                        string key=m.Groups[1].Value,v=Resolve(m.Groups[2].Value);
                        if(v==null) continue;
                        if(!constants.TryGetValue(key,out var set)) constants.Add(key,set=new HashSet<string>());
                        set.Add(v);
                    }
                }
                catch(Exception e) {x.Gap(r.Path+" · "+e.Message);}
                yield return .1f;
            }
            int i=0;
            foreach(var r in x.rows)
            {
                yield return .1f+.9f*++i/x.rows.Count;
                try
                {
                    if(texts.TryGetValue(r.Path,out string cs)) { Code(r,cs); Extra(r,cs); continue; }
                    bool yaml=new[]{"unity","prefab","asset","mat","anim","controller","spriteatlas","overridecontroller","playable","rendertexture"}.Contains(r.f.Ext);
                    if(!yaml && (!o.configs || !extensions.Contains(r.f.Ext))) continue;
                    if(r.f.size>(long)o.maxTextMB*1024*1024) { r.incomplete=true; r.Warn("Text limit / 文本超限"); x.notices.Add("Text limit · "+r.Path); continue; }
                    string s=File.ReadAllText(r.Path);
                    if(s.Take(256).Contains('\0')) {r.incomplete=true; r.Warn("Binary / 未解析二进制");continue;}
                    ParseGuids(r.Path,s,r);
                    if(yaml && o.inspectObjects) integrity.Inspect(r,s);
                    if(o.configs) { if(!yaml || s.Contains("Assets/") || s.Contains("http") || s.Contains("Address:")) Config(r,s,yaml); Extra(r,s); }
                }
                catch(Exception e) { x.Gap(r.Path+" · "+e.Message); }
            }
            foreach(var msg in x.rows.Where(r=>r.DynamicRisk).GroupBy(r=>r.f.Dir))
                x.notices.Add("Dynamic / 路径待复核 · "+msg.Key+" × "+msg.Count());
            foreach(var folder in AssetDatabase.GetAllAssetPaths().Where(p=>p.StartsWith("Assets/") && AssetDatabase.IsValidFolder(p)))
                if(Directory.Exists(folder) && !Directory.EnumerateFileSystemEntries(folder).Any()) x.notices.Add("Empty folder / 空目录 · "+folder);
            foreach(string meta in Directory.EnumerateFiles("Assets","*.meta",SearchOption.AllDirectories))
                if(!File.Exists(meta.Substring(0,meta.Length-5)) && !Directory.Exists(meta.Substring(0,meta.Length-5))) x.notices.Add("Orphan .meta · "+meta);
        }
    }
}
