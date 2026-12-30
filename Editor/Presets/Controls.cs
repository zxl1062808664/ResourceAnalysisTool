using System;
using System.Linq;
using System.IO;
using System.Text.RegularExpressions;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using static Zxl.AssetAnalyzer.Lang;

namespace Zxl.AssetAnalyzer
{
    internal sealed partial class AnalyzerWindow
    {
        bool editing,saving;
        Preset renaming;
        string input="",condition="";
        int key,rel,join,topN=100;
        readonly string[] ops={":","=",">",">=","<","<=","!=","~"};
        void DropQuerySort()
        {
            query=Regex.Replace(query,@"(?i)(^|\s)sort:\S+(\s+(desc|asc))?","").Trim();
        }
        void SortBy(string key,bool desc=true)
        {
            DropQuerySort();layout.sorts=new List<Sort>{new Sort(key,desc)};Filter();
        }
        void SortMenu()
        {
            var m=new GenericMenu();
            Item(m,L("编辑排序优先级","Edit priorities"),()=>editing=true);
            Item(m,L("重置","Reset"),()=>SortBy("size"));
            foreach(var c in Columns.All)
            {
                string name=c.title.Replace('/','·')+" / ";
                Item(m,name+L("降序","Descending"),()=>SortBy(c.key));
                Item(m,name+L("升序","Ascending"),()=>SortBy(c.key,false));
                Item(m,name+L("追加或反转","Append or reverse"),()=>{DropQuerySort();layout.Click(c.key,true);Filter();});
            }
            m.ShowAsContext();
        }
        void ColumnMenu()
        {
            var m=new GenericMenu();
            Item(m,L("固定名称","Freeze name"),()=>layout.frozen=!layout.frozen,layout.frozen);
            Item(m,L("重置布局","Reset"),()=>{layout=new Layout();Filter();});
            Item(m,L("全选","Show all"),()=>layout.visible=Columns.All.Skip(1).Select(c=>c.key).ToList());
            Item(m,L("仅名称","Name only"),()=>layout.visible.Clear());
            void Template(string title,string names)=>Item(m,title,()=>layout.visible=names.Split(' ').ToList());
            Template(L("内存","Memory"),"size imported packed memory gpu native device depsmemory ratio saving");
            Template(L("图片","Texture"),"size memory resolution original pixels format mip readable alpha transparent");
            Template(L("模型","Model"),"size native vertices triangles bones materials readable format");
            Template(L("音视频","Media"),"size memory duration hz channels audio width height fps bitrate");
            Template(L("预制体","Prefab"),"status nodes components levels materials deps depssize depsmemory");
            Template(L("引用","References"),"category status ref indirect deps depth island cycle risk proof");
            Template(L("引用分类","Reference classes"),"category strict ref indirect size memory potential status island risk loads observed proof");
            Template(L("资源包","Bundle"),"package group collector tags bundle address packed scope");
            m.AddSeparator("");
            foreach(var c in Columns.All.Skip(1)) Item(m,c.title.Replace('/','·')+"   ["+c.key+"]",()=>{
                if(!layout.visible.Remove(c.key)) layout.visible.Add(c.key);
            },layout.visible.Contains(c.key));
            m.ShowAsContext();
        }
        static readonly string[] Connectors={"AND","OR","AND NOT"};
        string[] columnNames;
        void Conditions()
        {
            EditorGUILayout.BeginVertical(EditorStyles.helpBox);
            EditorGUILayout.BeginHorizontal();
            if(columnNames==null) columnNames=Columns.All.Select(c=>c.title+" · "+c.key).ToArray();
            key=EditorGUILayout.Popup(key,columnNames,GUILayout.Width(154));
            rel=EditorGUILayout.Popup(rel,ops,GUILayout.Width(64));
            input=EditorGUILayout.TextField(input);
            join=EditorGUILayout.Popup(join,Connectors,GUILayout.Width(100));
            if(B(L("追加","Add"),72))
            {
                condition=Columns.All[key].key+ops[rel]+"\""+input.Replace("\"","")+"\"";
                DropQuerySort();query=(query==""?(join==2?"NOT ":""):"("+query+") "+Connectors[join]+" ")+condition;
                DropQuerySort();Filter();
            }
            GUILayout.Label("Top",GUILayout.Width(30));
            topN=EditorGUILayout.IntField(topN,GUILayout.Width(58));
            if(B(L("取前 N","Top N"),65)) {query=Regex.Replace(query,@"\btop:\d+","")+" top:"+Math.Max(1,topN);Filter();}
            if(B(L("选择前 N","Pick N"),84)) Choose(result.Take(Math.Max(1,topN)),1);
            EditorGUILayout.EndHorizontal();
            EditorGUILayout.BeginHorizontal();
            GUILayout.Label(L("排序优先级","Priority"),GUILayout.Width(92));
            for(int i=0;i<layout.sorts.Count;i++)
            {
                var sort=layout.sorts[i];
                if(!Columns.By.TryGetValue(sort.key,out var c)) continue;
                if(i>=5) {GUILayout.Label("+"+(layout.sorts.Count-i));break;}
                if(B((i+1)+" "+c.title+(sort.desc?" ↓":" ↑"))) {DropQuerySort();sort.desc=!sort.desc;Filter();}
                if(i>0 && B("‹",24)) {DropQuerySort();layout.sorts.RemoveAt(i); layout.sorts.Insert(i-1,sort);Filter();break;}
                if(B("×",20)) { DropQuerySort();layout.sorts.RemoveAt(i);Filter();break; }
            }
            if(B("+",27)) {DropQuerySort();layout.Click(Columns.All[key].key,true);Filter();}
            GUILayout.FlexibleSpace();
            EditorGUILayout.EndHorizontal();
            GUILayout.Label("t:Texture memory:>16MB   ·   (ext:png OR ext:jpg) NOT path:Plugins   ·   regex:\"Icon_[0-9]+\"   ·   native:?   ·   sort:-memory,ref",Small);
            EditorGUILayout.EndVertical();
        }
        void PresetEditor()
        {
            EditorGUILayout.BeginHorizontal();
            setName=EditorGUILayout.TextField(L("命名方案","Preset name"),setName);
            if(B(L("保存筛选、布局和选择","Save filter, layout and selection"),250) && !string.IsNullOrWhiteSpace(setName))
            {
                if(renaming!=null) { prefs.presets.Remove(renaming); renaming=null; }
                prefs.presets.RemoveAll(p=>p.name==setName);
                prefs.presets.Add(new Preset{name=setName,query=query,folder=folder,layout=JsonUtility.ToJson(layout),selection=chosen.ToList()});
                Save();saving=false;
            }
            EditorGUILayout.EndHorizontal();
        }
        void Presets()
        {
            var m=new GenericMenu();
            void Add(string zh,string english,string s)=>Item(m,L(zh,english),()=>ShowQuery(s));
            Add("完全无引用","Unreferenced",ReferenceClasses.Filter(ReferenceClasses.Strict));
            Add("完全无引用的图片","Unreferenced textures",ReferenceClasses.Textures);
            foreach(string id in ReferenceClasses.All)
                Item(m,L("引用分类/","Reference classes/")+ReferenceClasses.Label(id),()=>ShowQuery(ReferenceClasses.Filter(id)));
            m.AddSeparator("");
            Add("疑似未使用","Unused candidates","unused:true sort:size desc");
            Add("零直接引用","No incoming edges","ref:0 sort:size desc");
            Add("孤立组","Orphan groups","island:>0 sort:island");
            Add("循环引用","Cycles","cycle:true"); Add("间接引用","Indirect","status:Indirect");
            Add("收集但缺少调用依据","Collected only","status:Collected");
            Add("仅历史引用","History only","status:Historic"); Add("高引用","Frequently referenced","sort:ref desc top:100");
            Add("运行记录","Trace","loads:>0 OR observed:>0 OR failures:>0");
            Add("编辑器采样","Editor samples","native:>0 sort:-native");
            Add("真机峰值","Player peak","device:>0 sort:-device"); Add("打包体积","Packed size","packed:>0 sort:-packed");
            Add("含依赖内存","With dependencies","depsmemory:>0 sort:-depsmemory"); Add("显存排行","GPU","gpu:>0 sort:-gpu");
            foreach(int n in new[]{10,50,100,500}) Add("内存排行/前 "+n,"Memory/Top "+n,"memory:>0 sort:-memory top:"+n);
            Add("内存膨胀","Memory ratio","ratio:>10 sort:-ratio"); Add("可优化内存","Readable copies","saving:>0 sort:-saving");
            foreach(int n in new[]{2048,4096,8192}) Add("大图/"+n+"+","Image/"+n+"+","(width:>="+n+" OR height:>="+n+") sort:-pixels");
            Add("未压缩纹理","Uncompressed textures","issues:Uncompressed");Add("读写贴图","Readable textures","t:Texture readable:true");
            Add("多级纹理","Mipmaps","mip:true");Add("未使用 Shader","Shader candidates","t:Shader ref:0");
            Add("重复内容","Identical files","duplicate:true sort:-waste");Add("相似内容","Similarity","similar:>0 sort:-similar");
            Add("同名文件","Same name","same:>1 sort:name");Add("丢失引用","Missing","missing:>0 sort:-missing");
            Add("加载失败","Failed loads","failures:>0");Add("优化建议","Warnings","warnings:>0 sort:-warnings");
            Add("一年未改动候选","Old candidates","unused:true modified:<"+DateTime.Today.AddYears(-1).ToString("yyyy-MM-dd"));
            Add("新增","New","change:Added");Add("收藏","Favorites","favorite:true");
            Item(m,L("文件夹排行","Folder ranking"),()=>{ShowQuery(""); view=View.Folders;});
            foreach(var p in prefs.presets)
            {
                string root=L("我的方案/","Saved/")+p.name+"/";
                Item(m,root+L("使用","Apply"),()=>{
                    layout=JsonUtility.FromJson<Layout>(p.layout);chosen=new HashSet<string>(p.selection.Where(data.ids.ContainsKey));
                    folder=p.folder;subset=null;query=p.query;Filter();Recount();
                });
                Item(m,root+L("载入并重命名","Load and rename"),()=>{
                    setName=p.name;renaming=p;saving=true;
                    layout=JsonUtility.FromJson<Layout>(p.layout);chosen=new HashSet<string>(p.selection.Where(data.ids.ContainsKey));
                    folder=p.folder;subset=null;query=p.query;Filter();Recount();
                });
                Item(m,root+L("移除","Remove"),()=>{prefs.presets.Remove(p);Save();});
            }
            m.ShowAsContext();
        }

        void ChooseMenu()
        {
            var m=new GenericMenu();
            void Set(string title,Func<IEnumerable<Row>> rows)
            {
                Item(m,title+L("/全选","/Select"),()=>Choose(rows(),1));
                Item(m,title+L("/取消","/Clear"),()=>Choose(rows(),0));
                Item(m,title+L("/反选","/Invert"),()=>Choose(rows(),2));
            }
            Set(L("本页","Page"),()=>Current);
            Set(L("筛选结果","Results"),()=>result);
            Set(L("整个项目","Project"),()=>data.rows);
            Set(L("当前目录","Folder"),()=>data.rows.Where(r=>r.f.Dir==(folder==""?"Assets":folder)));
            Set(L("含子目录","Recursive"),()=>data.rows.Where(r=>folder=="" || Text.At(r.Path,folder)));
            Item(m,L("重复项，保留每组最高引用","Duplicates except most referenced"),()=>Choose(result.Where(r=>r.Duplicate)
                .GroupBy(r=>r.f.hash).SelectMany(g=>g.OrderByDescending(r=>r.prev.Count).ThenBy(r=>r.Path).Skip(1)),1));
            Item(m,L("仅查看已选","Show checked"),()=>Narrow(SelectionRows));
            Item(m,L("锁定勾选","Lock"),()=>locked=!locked,locked);
            Item(m,L("全部取消","Clear all"),()=>Choose(SelectionRows,0));
            m.ShowAsContext();
        }
        void RowMenu(Row r)
        {
            var m=new GenericMenu();
            Item(m,L("定位","Ping"),()=>Locate(r));
            Item(m,L("打开","Open"),()=>AssetDatabase.OpenAsset(AssetDatabase.LoadMainAssetAtPath(r.Path)));
            Item(m,L("资源管理器","Reveal"),()=>EditorUtility.RevealInFinder(Path.GetFullPath(r.Path)));
            void Copy(string name,string s)=>Item(m,L("复制/","Copy/")+name,()=>EditorGUIUtility.systemCopyBuffer=s);
            Copy("GUID",r.f.id);Copy("Name",r.f.Name);Copy("Path",r.Path);Copy("Full path",Path.GetFullPath(r.Path));
            Item(m,L("上游引用","Upstream"),()=>OpenTree(true));
            Item(m,L("下游依赖","Downstream"),()=>OpenTree(false));
            Item(m,L("选择同类型","Select type"),()=>Choose(result.Where(a=>a.f.type==r.f.type),1));
            Item(m,L("选择同格式","Select extension"),()=>Choose(result.Where(a=>a.f.Ext==r.f.Ext),1));
            Item(m,L("选择同尺寸","Select resolution"),()=>Choose(result.Where(a=>a.f.width==r.f.width && a.f.height==r.f.height && a.f.width>0),1));
            Item(m,L("选择同状态","Select status"),()=>Choose(result.Where(a=>a.state==r.state),1));
            Item(m,L("同名","Same name"),()=>Narrow(data.rows.Where(a=>string.Equals(a.f.Name,r.f.Name,StringComparison.OrdinalIgnoreCase))));
            Item(m,L("相似项","Similar"),()=>Narrow(data.rows.Where(a=>a==r || Graph.Similar(a,r))));
            if(r.island>0) Item(m,L("选择孤立组","Select island"),()=>Choose(data.rows.Where(a=>a.island==r.island),1));
            if(r.Duplicate) Item(m,L("查看完全重复组","Identical"),()=>Narrow(data.rows.Where(a=>a.f.hash==r.f.hash)));
            Item(m,L("收藏","Favorite"),()=>{Mark(r);r.mark.favorite=!r.mark.favorite;Save();},r.mark.favorite);
            m.ShowAsContext();
        }

        void ExportMenu()
        {
            var m=new GenericMenu();
            foreach(string ext in new[]{"csv","json","txt","html"})
            {
                foreach(var pair in new[]{(title:L("筛选结果","Results"),rows:result),(title:L("已选","Checked"),rows:SelectionRows),(title:L("全部","All"),rows:data.rows)})
                    Item(m,pair.title+"/"+ext.ToUpperInvariant(),()=>{
                        string p=EditorUtility.SaveFilePanel("Asset Analyzer",Application.dataPath+"/..","assets-"+Store.Stamp,ext);
                        if(!string.IsNullOrEmpty(p)) Reports.Export(p,data,pair.rows,new[]{Columns.By["name"]}.Concat(layout.visible.Where(Columns.By.ContainsKey).Select(k=>Columns.By[k])));
                    });
            }
            Item(m,L("保存快照","Save snapshot"),Snapshot);
            m.ShowAsContext();
        }
    }
}
