using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;

namespace Zxl.AssetAnalyzer
{
    internal static class Lang
    {
        internal static bool en;
        internal static string L(string cn,string english)=>en?english:cn;
        static readonly string[] Labels={"疑似未使用","仅历史","仅编辑器","无法确认","疑似引用","已收集","动态引用","间接引用","入口","观察到","已加载","受保护"};
        internal static string State(Usage u)=>en?u.ToString():Labels[(int)u];
    }
    [Serializable] internal sealed class Sort
    {
        public string key;
        public bool desc;
        public Sort(string name,bool reverse) {key=name; desc=reverse;}
    }

    [Serializable] internal sealed class Layout
    {
        public List<string> visible=new List<string>{"category","status","size","memory","native","gpu","ref","type","path"};
        public List<Sort> sorts=new List<Sort>{new Sort("size",true)};
        public List<string> keys=new List<string>();
        public List<float> widths=new List<float>();
        public float nameWidth=212, left=184, right=288, thumb=106;
        public bool frozen=true;
        internal float Width(Column c)
        {
            int i=keys.IndexOf(c.key);
            return i<0 || i>=widths.Count ? c.width : widths[i];
        }
        internal void Width(Column c,float w)
        {
            w=Math.Max(58,Math.Min(820,w));
            int i=keys.IndexOf(c.key);
            if(i<0) {keys.Add(c.key); widths.Add(w);} else widths[i]=w;
        }
        internal void Click(string key,bool multi)
        {
            var item=sorts.FirstOrDefault(v=>v.key==key);
            if(!multi) sorts.Clear();
            if(item!=null) item.desc=!item.desc;
            else item=new Sort(key,Columns.By[key].numeric);
            if(!sorts.Contains(item)) sorts.Add(item);
        }
        // Only materialize derived text keys when a comparison reaches that sort level.
        static Func<Row,string> SortText(Column c)
        {
            switch(c.key)
            {
                case "name":case "ext":case "folder":case "resolution":case "original":
                case "bundle":case "scope":case "issues":case "proof":
                    var cache=new Dictionary<Row,string>();
                    return row=>{
                        if(!cache.TryGetValue(row,out var text)) cache.Add(row,text=c.value(row));
                        return text;
                    };
                default:return c.value;
            }
        }
        internal void Apply(List<Row> rows)
        {
            var ordered=sorts.Where(s=>Columns.By.ContainsKey(s.key)).Select(s=>{
                var column=Columns.By[s.key];
                return (col:column,desc:s.desc,text:SortText(column));
            }).ToList();
            rows.Sort((a,b)=>{
                foreach(var sort in ordered)
                {
                    var c=sort.col;
                    int diff;
                    if(c.numeric)
                    {
                        double l=c.number(a),r=c.number(b);
                        if((l<0) != (r<0)) return l<0?1:-1;
                        diff=l.CompareTo(r);
                    }
                    else
                    {
                        var l=sort.text(a); var r=sort.text(b);
                        if(string.IsNullOrEmpty(l)!=string.IsNullOrEmpty(r)) return string.IsNullOrEmpty(l)?1:-1;
                        diff=EditorUtility.NaturalCompare(l??"",r??"");
                    }
                    if(diff!=0) return sort.desc?-diff:diff;
                }
                return string.CompareOrdinal(a.Path,b.Path);
            });
        }
    }

    internal sealed class Column
    {
        internal string key,cn,unit;
        internal string title=>Lang.L(cn,key);
        internal Func<Row,double> number;
        internal Func<Row,string> value;
        internal float width;
        internal bool numeric=>number!=null;
        internal string Show(Row row)
        {
            if(value!=null) return value(row)??"";
            double n=number(row);
            if(n<0) return "—";
            switch(unit)
            {
                case "bytes":return (key=="depsmemory" && row.partial?"≥ ":"")+Text.Bytes((long)n);
                case "date":return Text.Date((long)n);
                case "%":return n.ToString("P0");
                case "bool":return n>0?"✓":"·";
                default:return n.ToString("0.##")+(unit??"");
            }
        }
    }

    internal static class Columns
    {
        internal static readonly List<Column> All=new List<Column>();
        internal static readonly Dictionary<string,Column> By=new Dictionary<string,Column>(StringComparer.OrdinalIgnoreCase);
        static Columns()
        {
            void Add(Column c){All.Add(c);By.Add(c.key,c);}
            void S(string key,string title,Func<Row,string> get,int w=130) =>
                Add(new Column{key=key,cn=title,value=get,width=w});
            void N(string key,string title,Func<Row,double> get,string u="",int w=92) =>
                Add(new Column{key=key,cn=title,number=get,width=w,unit=u});
            void B(string key,string title,Func<Row,long> get) => N(key,title,r=>get(r),"bytes",114);
            void F(string key,string title,Func<Row,bool> get) => N(key,title,r=>get(r)?1:0,"bool");
            S("name","名称",r=>r.f.Name,220); S("path","路径",r=>r.Path,400); S("guid","GUID",r=>r.f.id,260);
            S("type","类型",r=>r.f.type); S("ext","扩展名",r=>r.f.Ext,75); S("folder","所在目录",r=>r.f.Dir,260);
            Add(new Column{key="status",cn="使用状态",value=r=>Lang.State(r.state),number=r=>(int)r.state,width=115});
            S("category","引用分类",r=>ReferenceClasses.Label(r.category),138);
            F("strict","完全无引用",r=>r.Strict);
            B("potential","理论可释放",r=>r.potential);
            F("incomplete","读取不完整",r=>r.incomplete || r.f.failed);
            B("size","源文件",r=>r.f.size); B("imported","导入产物",r=>r.f.imported); B("packed","打包大小",r=>r.packed);
            B("memory","预估内存",r=>r.f.memory); B("gpu","预估显存",r=>r.f.gpu); B("native","编辑器采样",r=>r.f.native);
            B("device","设备采样峰值",r=>r.device); B("depsmemory","含依赖内存",r=>r.depMemory); B("depssize","含依赖文件",r=>r.depSize);
            N("ratio","内存/文件",r=>r.f.size>0?(double)r.f.memory/r.f.size:-1,"×");
            B("saving","可读副本估算",r=>r.f.saving); B("reclaim","候选体积",r=>r.Candidate?r.f.size:0);
            N("ref","直接引用",r=>r.prev.Count); N("indirect","间接引用",r=>r.indirect); N("deps","直接依赖",r=>r.next.Count);
            N("depth","入口深度",r=>r.depth); N("island","孤立组",r=>r.island>0?r.island:-1); F("cycle","循环",r=>r.cycle);
            N("copies","同内容数量",r=>r.copies>0?r.copies:-1); N("similar","相似数",r=>r.similar);
            N("same","同名数",r=>r.sameName); B("waste","重复组冗余",r=>r.Duplicate?(r.copies-1)*r.f.size:0);
            N("risk","风险 0–3",r=>r.Risk); N("missing","缺失",r=>r.missing); N("warnings","提示数",r=>r.issues.Count);
            N("loads","成功加载",r=>r.loads); N("observed","观察次数",r=>r.observations); N("failures","加载失败",r=>r.failures);
            S("first","首次加载 UTC",r=>r.first,190); S("last","最后加载 UTC",r=>r.last,190);
            N("created","创建时间",r=>r.f.created,"date",150); N("modified","修改时间",r=>r.f.modified,"date",150);
            S("change","变化",r=>r.change); S("format","格式",r=>r.f.format);
            N("width","宽度",r=>r.f.width); N("height","高度",r=>r.f.height); N("pixels","像素数",r=>r.f.pixels);
            S("resolution","分辨率",r=>r.f.width<0?"":r.f.width+"×"+r.f.height);
            S("original","原始尺寸",r=>r.f.sourceW<0?"":r.f.sourceW+"×"+r.f.sourceH);
            N("readable","Read/Write",r=>r.f.pixels<0 && r.f.vertices<0?-1:r.f.readable?1:0,"bool");
            N("mip","MipMap",r=>r.f.pixels<0?-1:r.f.mip?1:0,"bool");
            N("alpha","Alpha",r=>r.f.sourceW<0?-1:r.f.alpha?1:0,"bool");
            N("transparent","透明比例",r=>r.f.transparent,"%");
            N("vertices","顶点",r=>r.f.vertices); N("triangles","三角面",r=>r.f.triangles); N("bones","骨骼",r=>r.f.bones);
            N("materials","材质数",r=>r.f.materials); N("nodes","节点",r=>r.f.nodes); N("components","组件",r=>r.f.components);
            N("levels","层级深度",r=>r.f.levels); N("textures","贴图数",r=>r.f.textures); S("shader","Shader",r=>r.f.shader);
            N("duration","时长",r=>r.f.duration,"s"); N("hz","采样率",r=>r.f.hz,"Hz"); N("channels","声道",r=>r.f.channels);
            S("audio","加载模式",r=>r.f.audioMode); N("fps","帧率",r=>r.f.fps); N("bitrate","平均码率",r=>r.f.bitrate,"bps");
            S("package","包名",r=>r.package); S("group","分组",r=>r.group); S("tags","标签",r=>r.tags);
            S("collector","收集路径",r=>r.collector,240); S("assembly","程序集",r=>r.assembly);
            S("address","资源地址",r=>r.address,220); S("bundle","资源包",r=>string.Join(", ",r.bundles),230);
            S("scope","地区/平台",r=>string.Join(", ",r.scopes),200); S("hash","内容摘要",r=>r.f.hash,290);
            S("note","备注",r=>r.mark?.note,180); F("favorite","收藏",r=>r.mark?.favorite==true);
            F("unused","候选",r=>r.Candidate); F("duplicate","重复",r=>r.Duplicate); F("keep","锁定",r=>r.hardLock || r.mark?.keep==true);
            S("issues","提示",r=>string.Join(" · ",r.issues),280); S("proof","依据",r=>string.Join(" · ",r.evidence),280);
            By["t"]=By["type"]; By["refs"]=By["ref"];
        }
    }
}
