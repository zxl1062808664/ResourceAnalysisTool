using System;
using System.Collections.Generic;

namespace Zxl.AssetAnalyzer
{
    internal enum GuideTopic
    {
        Start, Scan, Status, Browse, Search, Sort, Memory, Links, Duplicates, Modules,
        History, Safety, Display, Shortcuts, Troubleshooting
    }

    internal enum GuideKind { Text, Tip, Risk }

    internal readonly struct GuidePoint
    {
        internal readonly int chapter, section;
        internal GuidePoint(int chapter,int section=0) { this.chapter=chapter; this.section=section; }
        internal bool Same(GuidePoint other)=>chapter==other.chapter && section==other.section;
    }

    // Both languages live together so that a search or language change keeps its section.
    internal static class GuideBook
    {
        internal sealed class Entry
        {
            internal string id,cn,en,bodyCn,bodyEn,query;
            internal GuideKind kind;
            internal string Title(bool english)=>english?en:cn;
            internal string Body(bool english)=>english?bodyEn:bodyCn;
            internal bool Contains(string term)=>Has(cn,term) || Has(en,term) || Has(bodyCn,term) ||
                Has(bodyEn,term) || Has(query,term);
        }
        internal sealed class Chapter
        {
            internal string cn,en;
            internal readonly List<Entry> entries=new List<Entry>();
            internal string Title(bool english)=>english?en:cn;
        }
        internal static readonly Chapter[] Chapters=Build();

        static bool Has(string value,string term)=>value!=null && value.IndexOf(term,StringComparison.OrdinalIgnoreCase)>=0;

        // Return each matching section just once. A chapter title alone points to its first section.
        internal static void Search(string term,List<GuidePoint> hits)
        {
            hits.Clear();
            if(string.IsNullOrWhiteSpace(term)) return;
            term=term.Trim();
            for(int i=0;i<Chapters.Length;i++)
            {
                Chapter page=Chapters[i];
                bool title=Has(page.cn,term) || Has(page.en,term);
                for(int j=0;j<page.entries.Count;j++)
                    if((j==0 && title) || page.entries[j].Contains(term)) hits.Add(new GuidePoint(i,j));
            }
        }

        internal static GuidePoint Context(Page page,View view,int tab,bool hasIndex,bool scanning,bool editing,int metric,string query=null)
        {
            GuidePoint At(GuideTopic topic,string id=null)
            {
                int chapter=(int)topic;
                int section=id==null?0:Chapters[chapter].entries.FindIndex(e=>e.id==id);
                return new GuidePoint(chapter,Math.Max(0,section));
            }
            if(scanning) return At(GuideTopic.Scan,"progress");
            switch(page)
            {
                case Page.History:return At(GuideTopic.History);
                case Page.Recovery:return At(GuideTopic.Safety,"restore");
                case Page.Setup:
                    switch(tab)
                    {
                        case 1:return At(GuideTopic.Scan,"roots");
                        case 2:return At(GuideTopic.Scan,"rules");
                        case 3:return At(GuideTopic.Status,"regions");
                        case 4:return At(GuideTopic.History,"settings");
                        case 5:return At(GuideTopic.Display);
                        default:return At(GuideTopic.Modules);
                    }
            }
            if(!hasIndex) return At(GuideTopic.Start);
            if(page==Page.Scope) return At(GuideTopic.Status,"coverage");
            if(page==Page.Packs) return At(GuideTopic.Modules,"packs");
            if(page!=Page.Browser) return At(GuideTopic.Start,"overview");
            if(editing) return At(GuideTopic.Search,"builder");
            if(view==View.Table && !string.IsNullOrEmpty(query) &&
                (Has(query,"strict:") || Has(query,"category:") || Has(query,"ref:0") || Has(query,"potential:")))
                return At(GuideTopic.Status,"strict");
            switch(view)
            {
                case View.Grid:return At(GuideTopic.Browse,"grid");
                case View.Folders:return At(GuideTopic.Browse,"folders");
                case View.Tree:return At(GuideTopic.Links);
                case View.Nodes:return At(GuideTopic.Links,"graph");
                case View.Map:return At(GuideTopic.Browse,"map");
                case View.Stats:return metric==1 || metric==2 || metric==8 ? At(GuideTopic.Memory,"stats"):At(GuideTopic.Browse,"stats");
                case View.Compare:return At(GuideTopic.Browse,"compare");
                default:return At(GuideTopic.Browse);
            }
        }

        static Chapter[] Build()
        {
            var pages=new Chapter[(int)GuideTopic.Troubleshooting+1];
            Chapter page=null;
            void Topic(GuideTopic key,string cn,string en)
            {
                page=new Chapter{cn=cn,en=en};
                pages[(int)key]=page;
            }
            void Add(string id,string cn,string en,string bodyCn,string bodyEn,string query=null,GuideKind kind=GuideKind.Text)
            {
                page.entries.Add(new Entry{id=id,cn=cn,en=en,bodyCn=bodyCn,bodyEn=bodyEn,query=query,kind=kind});
            }
            const GuideKind tip=GuideKind.Tip,risk=GuideKind.Risk;

            Topic(GuideTopic.Start,"快速入门","Getting started");
            Add("first","第一次找未使用资源","Find your first candidates",
                "从 Tools → 资源分析中心 打开工具。先到「设置 → 可选扩展」核对框架，再到「扫描设置」检查入口。启用构建场景，或把启动预制体、配置目录加入额外入口。保存设置后点「深度扫描」。",
                "Open Tools → 资源分析中心. Check Settings → Extensions, then Scanning. Enable your build scenes or add startup prefabs and configuration folders as roots. Save settings and run Deep scan.");
            Add("overview","读懂总览","Read the overview",
                "先看「待复核」与「缺失引用」。在「完全无引用」区域点「查看全部」或「仅看图片」进入资源列表。引用分类统计和列表都会排除隐藏目录，顶部卡片和下方类型图覆盖整个索引。点击体积或图中条形也能打开筛选结果。",
                "Review gaps and missing references first. Under Unreferenced, click View all or Textures. Reference counts and Browse honor hidden folders. The top cards and bars cover the whole index. Click a byte total or bar to inspect its files.");
            Add("walkthrough","从候选走到证据","Review a candidate",
                "复制下方条件，粘贴到「资源浏览」搜索框。单击一个文件查看右侧的依据和诊断，点「引用」查看来源。勾选后用底部的「影响分析」检查外部影响。确认需要保留时加入白名单。",
                "Copy the example into the Browse search box. Select a file to read the evidence and diagnostics. Click Uses to see owners. Check its box and run Impact to review other affected files. Use Keep to protect it.",
                "unused:true sort:-size top:50");
            Add("review","先核对运行时入口","Check runtime entry points",
                "静态分析可能漏掉远程配置、反射和运行时拼接的路径。即使没有直接引用，也要检查分包、热更新和真机记录。查看本说明或复制查询都不会修改资源。",
                "Remote settings, reflection and generated paths can escape static analysis. Check bundles, hot updates and player traces even when the incoming count is zero. Reading this guide and copying examples leave your files untouched.",kind:tip);

            Topic(GuideTopic.Scan,"扫描功能","Scanning");
            Add("types","选择扫描方式","Choose a scan",
                "右上角下拉菜单提供三种扫描。快速扫描建立文件与依赖索引，适合先看目录和引用。全面扫描增加导入产物、对象指标和文件内容比对。深度扫描继续解析代码、配置和序列化路径，适合评估清理候选。",
                "Use the top-right menu. Quick indexes files and dependencies. Full adds imported artifacts, object metrics and file comparison. Deep also resolves code, configuration and serialized paths. Use Deep when reviewing cleanup candidates.");
            Add("incremental","什么时候用增量","When to use Update",
                "完成深度扫描后，少量文件改动可以点「增量」。工具复用条件相符的文件记录，重新计算全局依赖。扫描模式、平台、版本或配置改变时可能重新检查全部文件。切换构建目标或收集规则后建议重新深度扫描。",
                "After a deep scan, use Update for small edits. Matching file records can be reused while global reachability is rebuilt. Mode, target, version or option changes can force a full inspection. Run Deep scan after changing build targets or collectors.");
            Add("progress","扫描中如何暂停或取消","Pause or cancel",
                "进度条显示当前阶段。点「暂停」可暂缓后续步骤，点「继续」恢复。取消时保留上次完成的索引。扫描过程中避免进入播放模式或更改资源，若出现过期提示，请再次更新。",
                "The progress bar shows the current stage. Pause suspends further steps and Resume continues. Cancel keeps the previous completed index. Avoid Play Mode or asset edits during scanning. Update if a stale warning appears.");
            Add("roots","入口、保护与隐藏","Roots, protection and exclusions",
                "在「设置 → 扫描设置」填写 Assets 开头的路径，多项用分号分隔。额外入口会沿依赖向下传播。保护目录可见且受保护，「隐藏并保护」还会从浏览结果中隐藏资源。两者都保留依赖证据。历史场景可在「历史内容」中指定。",
                "Under Settings → Scanning, enter paths starting with Assets. Separate multiple paths with semicolons. Roots propagate through dependencies. Keep paths remain visible, while Excluded paths are protected and hidden from Browse. Both retain dependency evidence. Use History roots for archived content.");
            Add("rules","添加动态加载规则","Add a custom loader",
                "在「动态加载规则」点「新增加载规则」。例如 UIManager.Open(\"Shop\") 可填方法 UIManager.Open、路径参数序号 0、默认目录 Assets/UI、扩展名 .prefab。可选正则用第一个捕获组提取路径。打开「可选扩展」中的自定义调用和扩展，保存后深度扫描，检查目标文件的依据。",
                "In Load rules, add UIManager.Open for a call such as UIManager.Open(\"Shop\"). Set Argument to 0, Directory to Assets/UI and Extension to .prefab. Optional regex uses the first capture group. Enable Custom rules and extensions, save, run Deep scan and inspect the target’s evidence.");
            Add("budget","控制扫描开销","Limit scan cost",
                "主线程分帧预算控制扫描步骤的调度。单个大型模型或收集器调用可能超过预算。关闭对象检查会留下覆盖缺口，快速和全面扫描也会锁定清理。仅想改善滚动时请调整「显示性能」。",
                "The frame budget schedules scan steps. A large model or collector call may exceed it. Turning off object inspection leaves a coverage gap. Quick and Full also lock cleanup. Use Display settings to tune scrolling.",kind:tip);

            Topic(GuideTopic.Status,"资源状态","Usage states");
            Add("coverage","先看分析覆盖","Check coverage first",
                "「分析覆盖」列出缺口、未解析调用和扫描记录。点击状态行可查看该类资源。若提示没有有效入口，检查启用的场景和额外入口。若提示模块缺失，核对框架安装和开关，再重新扫描。",
                "Coverage lists gaps, unresolved calls and scan notes. Click a state to open its files. For missing roots, check enabled scenes and extra roots. For missing adapters, check installations and switches, then scan again.");
            Add("sources","入口、间接引用、动态引用","Root, Indirect and Dynamic",
                "入口来自场景、明确配置等。间接引用表示沿依赖可达。动态引用表示工具解析到了加载目标。选中一项，在「依据与最短入口路径」逐级打开来源，核对实际加载逻辑。",
                "Root marks an entry such as a scene or configured root. Indirect indicates a dependency path. Dynamic indicates a resolved load target. Select a file and follow Evidence and root path to check how it is reached.",
                "status:Root OR status:Indirect OR status:Dynamic");
            Add("runtime","已收集、观察到、已加载","Collected, Observed and Loaded",
                "已收集表示资源被收集规则、特殊目录或构建报告收录。观察到表示场景依赖采样发现了它。已加载来自成功加载记录。核对「成功加载」「观察次数」「加载失败」三列时分别解读。",
                "Collected means a collector, special folder or build report includes the asset. Observed comes from scene dependency sampling. Loaded comes from a successful load record. Read loads, observed and failures separately.",
                "status:Collected OR observed:>0 OR loads:>0");
            Add("uncertain","疑似引用与无法确认","Possible and Unknown",
                "含糊的字符串、多目标路径或失败记录可能产生疑似引用。覆盖不足或读取异常可能导致无法确认。检查诊断、配置和目标平台，再用运行记录补充证据。",
                "Ambiguous text, multiple targets or failed loads can produce Possible. Partial coverage or read failures can lead to Unknown. Review diagnostics, configuration and platform, then collect runtime evidence.",
                "status:Possible OR status:Unknown");
            Add("guards","仅历史、仅编辑器与受保护","Historic, Editor and Protected",
                "仅历史常见于未启用场景及其依赖。仅编辑器表示有编辑器来源。受保护可来自白名单、保护目录或代码等保留类型。状态与锁定标记可能同时存在，可用 keep:true 检查保护范围。",
                "Historic often covers disabled scenes and their dependencies. Editor indicates editor-side evidence. Protected can come from Keep, protected folders or reserved file types. Check keep:true for locks independently of the displayed state.",
                "status:Historic OR status:Editor OR keep:true");
            Add("candidate","零引用与疑似未使用","Zero references and candidates",
                "ref:0 只统计直接来源数为零的文件，入口也可能满足。疑似未使用表示本次分析未发现有效入口路径，且没有单项保护或不完整标记。它仍可能被动态加载，执行隔离前需要人工核实。",
                "ref:0 finds files with no incoming references. A root can match it. Candidates have no established entry path or per-file protection or incomplete flag in this scan. A runtime loader may still use them. Review before isolation.",
                "unused:true ref:0 sort:-size",risk);
            Add("regions","地区与平台对照","Regions and platforms",
                "在「设置 → 地区与平台」指定地区、平台、入口路径或配置字段，保存并深度扫描。在分析覆盖中选择 A 与 B，A ∩ B 查看共用资源，A − B 查看仅 A 命中的资源。「无记录」表示没有分组证据。",
                "Set region, platform, roots or config key under Settings → Regions. Save and run Deep scan. Choose A and B in Coverage. A ∩ B shows shared files and A − B shows files in A outside B. Unknown means no group evidence.");

            Add("strict","完全无引用与零直接引用","Unreferenced and zero incoming",
                "先完成深度扫描。以 A.png 为例，严格结果要求直接和间接来源都为零，且没有入口、代码配置、收集、构建、运行、保护或风险依据。在总览点「仅看图片」可按内存查看。下方示例只找名为 A.png 的严格匹配项。",
                "Run a Deep scan. A.png qualifies only with no direct or indirect owners and no entry, code, configuration, collection, build, runtime, protection or warning evidence. Click Textures in the overview to rank by RAM. This example looks for A.png.",
                "name:=A.png strict:true");
            Add("classes","九种引用分类怎么读","Read the nine filters",
                "在「快捷筛选 → 引用分类」选择类别。零直接引用包含其他分类里来源数为零的文件，不能把九项相加。列表主分类为「零直接引用」时表示仍有提示等原因未通过严格筛选。历史、编辑器、仅收集分别表示单一来源。模糊路径标为疑似动态引用，明确入口、可达依赖和运行证据标为确认有引用。证据混合、保护或覆盖不足时可能无法判断。",
                "Choose Presets → Reference classes. Zero incoming overlaps other filters. As a primary label, Zero marks files that failed a strict check. History, Editor and Collected indicate one source kind. Ambiguous paths are possible dynamic references. Entries, reachable dependencies and runtime evidence are confirmed. Mixed, protected or incomplete evidence can be unknown.",
                "ref:0 sort:-size");
            Add("orphan","废弃预制体引用的图片","Images used by orphan prefabs",
                "若旧预制体 B 引用 A.png，但 B 没有任何有效入口，A.png 属于孤立引用。选中图片后点「查看谁引用了我」或「查看同一孤立组」，核对 B 和整组用途。图像仍有直接来源，不能当作完全无引用。",
                "If an unreachable prefab B references A.png, that image is isolated. Select it and click Inspect owners or Show entire island. Review B and the group. The image still has a direct owner.",
                "category:=Isolated sort:island,-size");
            Add("potential","可释放空间与判定范围","Potential savings and scope",
                "「理论可释放」只累加完全无引用的源文件字节，每个文件计一次。隔离保留副本。横线表示尚不可判定，先检查「分析覆盖」。范围限于本次扫描和已导入记录。远程配置、反射、运行时拼接和未覆盖的包外引用仍需核对，切勿据此直接删除。",
                "Potential sums each strictly unreferenced source file once. Isolation retains backups. A dash means unavailable. Check Coverage. This scan and imported records cannot exclude remote requests, reflection, generated addresses or external references. Review before cleanup.",
                "(t:Texture OR t:=Sprite) strict:true sort:-memory,-size",risk);

            Topic(GuideTopic.Browse,"资源浏览","Browsing assets");
            Add("table","浏览列表与详情","Use the list and inspector",
                "左侧目录限定范围，中间表格显示资源，右侧显示选中项。单击行查看详情，双击打开，右键可定位或复制路径。拖动分隔线调整宽度。点「全部」回到全项目列表，点「去除筛选」清空条件和目录范围。",
                "Use the left tree to scope the table. Click a row for details, double-click to open, or right-click to locate or copy paths. Drag dividers to resize panes. All returns to the full list. Reset search clears the query, folder and subset.");
            Add("selection","选中一项与批量勾选","Focus and check files",
                "单击决定详情指向的资源。复选框决定底部影响分析、白名单和对比使用的集合。「批量选择」可按本页、筛选结果或整个项目全选、取消、反选。切换目录或条件前可锁定勾选。执行批量操作前核对底部数量。",
                "A click focuses one file. Checkboxes determine the set used for Impact, Keep and Compare. Use Select to check, clear or invert a page, results or the project. Lock the checks while browsing. Review the count before a batch action.",kind:tip);
            Add("grid","缩略图与分页","Thumbnails and paging",
                "切到「缩略图」，拖动顶部滑杆改变格子大小。右上角可选择连续浏览或每页 50、100、500 项。快速滚动时先显示类型图标，停下后再补预览。点「详情」可收起右侧面板。",
                "Switch to Grid and drag the size slider. Choose All or pages of 50, 100 or 500. Fast scrolling can show type icons before previews arrive. Use Info to hide the inspector.");
            Add("folders","目录排行与下钻","Rank folders",
                "切到「目录」，选择层级深度和统计指标。条形表示相对当前最大值的比例。点击目录查看下一级，点击返回上级按钮向上浏览。候选数和未知内存数可以帮助判断哪些目录值得先查。",
                "In Folders, set the depth and metric. Each bar is relative to the largest value. Click a folder to drill down and use the parent button to move up. Review candidate counts and unknown estimates when prioritizing folders.");
            Add("stats","按维度统计","Group the current results",
                "在「统计」按类型、扩展名、使用状态、包名、地区、孤立组、重复组或单个资源聚合。选择文件体积、打包体积、候选比例等指标。点击分组进入子集，点击单条资源查看详情。",
                "Charts groups results by type, extension, usage, package, scope, island, duplicate set or asset. Choose a metric such as file size, packed bytes or candidate ratio. Click a group to narrow results or a single item for details.");
            Add("map","看懂矩形图","Read the treemap",
                "先筛选资源，再切到「矩形图」。可以按类型分组，再把指标设为预估内存。矩形越大，该组在当前指标下的数值越高。只绘制正值，未知或零值请回列表核对。点击矩形继续查看。",
                "Filter the list, then open Map. Try Type with Est. RAM. Larger areas represent larger values of the selected metric. Only positive values are drawn. Check unknown or zero values in the list. Click a rectangle to inspect it.");
            Add("compare","横向对比资源","Compare side by side",
                "在列表或缩略图勾选资源后切到「对比」。最多同时展示 12 项，左右滚动看不同资源，上下滚动看字段。点击名称查看详情。只想对比某几项时，先从批量选择中取消全部再勾选。",
                "Check files in List or Grid and switch to Compare. Up to 12 items are shown. Scroll horizontally between files and vertically through fields. Click a name for details. Use Clear all before selecting a specific set.");

            Topic(GuideTopic.Search,"搜索与筛选","Search and filters");
            Add("syntax","输入查询条件","Write a query",
                "在「资源浏览」搜索框输入普通文字，匹配路径、GUID、地址或备注。字段名可从「条件」或「列设置」查找。冒号表示包含，等号精确匹配，!= 排除精确值。含空格的值用英文双引号包裹。复制示例后需自行粘贴到搜索框。",
                "In Browse, plain text searches paths, GUIDs, addresses and notes. Find field keys in Filters or Columns. Use a colon for contains, = for exact matches and != to exclude an exact value. Quote values containing spaces. Paste copied examples into the search box.",
                "path:\"Assets/Art Work\" ext:png");
            Add("builder","用条件面板拼查询","Build filters visually",
                "点「条件」，选择字段、比较符和值，再选 AND、OR 或 AND NOT 并点「追加」。多个条件用空格连接时默认同时满足。需要分组时用括号。点「取前 N」限制结果数，点「选择前 N」勾选前几项。",
                "Open Filters, pick a field and operator, enter a value, choose AND, OR or AND NOT, then click Add. Spaces imply AND. Use parentheses for groups. Top N limits results and Pick N checks the first items.",
                "(ext:png OR ext:jpg) NOT path:Plugins");
            Add("numbers","数值、日期与未知值","Numbers, dates and unknowns",
                "数值支持 >、>=、<、<=。体积单位按 1024 进位。日期可用年-月-日。用问号查询缺少数据的字段，例如 native:?。下面找出至少 16 MB 且有重复内容的纹理。",
                "Use >, >=, < and <= for numbers. Byte units use powers of 1024. Dates accept YYYY-MM-DD. Use ? for an unknown field, for example native:?. This query finds duplicate textures estimated at 16 MB or more.",
                "t:Texture memory:>=16MB duplicate:true sort:-memory");
            Add("regex","按文件名使用正则表达式","Match file names with a regex",
                "字段后写 :~，可按模式筛选内容。下方示例匹配文件名中含 Icon_ 和连续数字的资源。regex 字段默认查询路径。表达式出错时先清空搜索，再逐个追加条件。",
                "Use :~ after a field for a pattern match. This example looks for Icon_ followed by digits in the file name. The regex alias targets the path. If parsing fails, clear the box and add one clause at a time.",
                "name:~\"Icon_[0-9]+\"");
            Add("presets","保存常用筛选","Save your work",
                "点「保存方案」输入名称，保存查询、目录、列布局、排序和勾选集合。之后从「快捷筛选 → 我的方案」使用、重命名或移除。重名保存会覆盖原方案。收藏资源可用下面的条件找回。",
                "Use Save preset to store a name, query, folder, columns, sorting and checked files. In Presets → Saved you can apply, rename or remove it. Saving under an existing name replaces that preset. Find favorites with this query.",
                "favorite:true sort:name");

            Topic(GuideTopic.Sort,"排序与列设置","Sorting and columns");
            Add("order","设置多列排序","Set multiple sort keys",
                "单击列头按该列排序，再点一次反转。按住 Shift 点击其他列追加排序。箭头旁的数字表示优先级。「条件」面板可前移、反转或移除排序项。下面先按内存降序，再按引用数升序，最后按名称排序。",
                "Click a header to sort, then click again to reverse. Shift-click another header to add a key. Numbers show precedence. In Filters, promote, reverse or remove keys. This example sorts by descending RAM, ascending references and then name.",
                "sort:-memory,ref,name");
            Add("rank","取内存排行前 100","Rank the top 100 by RAM",
                "从「快捷筛选 → 内存排行」选择数量，或使用 sort 和 top。减号表示降序，无符号表示升序。未知数值始终排在已知值之后。先清除目录或子集限制，才能查看全项目排行。",
                "Pick a count in Presets → Memory or combine sort and top. A minus means descending. Unsigned keys sort ascending. Unknown metrics sort last in both directions. Clear folder and subset restrictions for a project-wide ranking.",
                "memory:>0 sort:-memory top:100");
            Add("columns","定制表格列","Customize columns",
                "在「列设置」选择内存、图片、模型、音视频、预制体、引用或资源包模板。可固定名称列，勾选其他列后拖动列头换序。拖动右边界调宽，双击边界按前 200 项估算合适宽度。右键列头也可隐藏该列。",
                "Use Columns to choose Memory, Texture, Model, Media, Prefab, References or Bundle. Freeze the name column, toggle fields and drag their headers to reorder. Drag a right border to resize or double-click to fit up to 200 rows. Right-click a header to hide it.");

            Topic(GuideTopic.Memory,"内存分析","Memory analysis");
            Add("bytes","先分清磁盘和内存","Separate storage and memory",
                "「列设置 → 内存」可同时查看源文件 size、导入产物 imported、打包大小 packed 和预估内存 memory。压缩后的 PNG 可能很小，加载后需要按目标格式展开。检查预估内存与文件体积比值较大的对象。",
                "Columns → Memory shows source size, imported artifacts, packed bytes and estimated RAM. A small compressed PNG may expand substantially in the target format. Inspect files with high memory-to-file ratios.",
                "ratio:>10 sort:-ratio");
            Add("texture","定位纹理占用","Find expensive textures",
                "纹理估算会考虑尺寸、压缩分块、MipMap 和 Read/Write 副本。先在扫描设置中选择纹理估算平台，再查看可读纹理。显存 gpu 与预估内存有重叠，两列相加会重复计入部分开销。",
                "Texture estimates consider size, compression blocks, mipmaps and readable copies. Choose the texture platform under Scanning and review readable textures. GPU and RAM estimates overlap. Adding them can double-count memory.",
                "t:Texture readable:true sort:-saving",tip);
            Add("samples","编辑器采样与设备峰值","Editor and player samples",
                "native 是扫描时主对象的编辑器原生内存。device 是运行记录里该资源的最高有效设备采样值。两项都无法代表整个进程的峰值。横线表示未知，需先启用对象采样或导入运行记录。",
                "native measures the main object in the editor at scan time. device is the largest valid player sample recorded for this asset. Neither measures peak process memory. A dash means unknown. Enable native sampling or import a trace.",
                "device:>0 sort:-device");
            Add("stats","含依赖内存如何去重","Account for dependencies",
                "在「统计」选择「含依赖内存」，或在列表勾选多个资源查看底部汇总。每个集合内的共享依赖只计一次。直接相加多个资源的 depsmemory 可能重复计算。≥ 表示只包含已知部分。",
                "Choose Deps RAM in Charts or check several files and read the bottom summary. Shared dependencies count once within each set. Summing individual depsmemory values can count them repeatedly. ≥ indicates a partial estimate.",
                "depsmemory:>0 sort:-depsmemory top:50");
            Add("unknown","找出未测到的对象","Locate missing measurements",
                "用下面的条件找出缺少编辑器采样的资源。检查对象检查和原生内存采样开关，更新索引。某些类型缺少可用数据，应在目标设备上进一步确认。",
                "Find missing editor samples with this query. Check object inspection and native sampling, then refresh the index. Some asset types have limited data. Confirm on the target device.",
                "native:? sort:-size");


            Topic(GuideTopic.Links,"引用与依赖","References and dependencies");
            Add("tree","谁在用它，它又用了什么","Trace in either direction",
                "先单击列表中的资源。在详情点「引用」向上找使用它的文件，点「依赖」向下找它用到的文件。在引用树中切换方向，调整深度（1–12），用三角形折叠分支。点名称将它设为新起点，点 ◎ 在项目中定位。",
                "Select a row. In Info, click Uses to trace owners or Deps to trace dependencies. In the tree, change direction, set depth from 1 to 12 and fold branches with the arrows. Click a name to make it the new root or ◎ to locate it in the project.");
            Add("graph","在关系图中追踪路径","Explore the graph",
                "滚轮缩放，拖动背景平移，拖动节点调整位置，双击节点重新聚焦。「重置」还原布局和缩放。「DOT」导出图数据供 Graphviz 查看。关系图最多显示 250 个节点，引用树最多显示 1500 个。达到上限时从子节点继续。",
                "Scroll to zoom. Drag the background to pan or drag nodes to arrange them. Double-click to refocus. Reset restores layout and zoom. Use DOT to export for Graphviz. The graph shows up to 250 nodes and the tree up to 1,500. Continue from a child to explore further.",kind:tip);
            Add("fields","定位到组件和字段","Find a component or field",
                "引用数统计来源文件。一个预制体里十个字段使用同一张图，直接来源仍只计一个。到详情的「引用位置」点「检查序列化字段」，单击可定位的结果。涉及未打开的场景时，先自行打开场景再检查。",
                "The count measures owner files. Ten fields in one prefab count as one direct owner. Under Reference locations, click Inspect serialized fields and choose a result to locate it. Open any closed scene yourself before inspecting it.");
            Add("cycle","循环与重复访问","Cycles and revisited nodes",
                "循环表示能沿有向依赖回到自身。树中的 ↻ 提示循环，↪ 表示该文件已经出现过，共享依赖也会出现此标识。先沿上游检查入口，再决定是否需要拆分循环。",
                "A cycle is a directed path back to the same file. In the tree, ↻ identifies a cycle. A ↪ marks any repeated visit, including shared dependencies. Trace owners to an entry point before deciding whether to break the cycle.",
                "cycle:true");
            Add("island","一起检查孤立组","Review islands together",
                "按孤立组编号排列，右键选择同一孤立组，核对组内相互引用和组外入口。组内可能存在有效的动态加载路径，不能仅根据编号清理。",
                "Sort by island ID and right-click to select the island. Check internal references and external entry points. Dynamic loaders may still reach these files. An island ID alone cannot justify removal.",
                "island:>0 sort:island");

            Topic(GuideTopic.Duplicates,"重复与相似资源","Duplicates and similarity");
            Add("duplicate","先找可节省空间最大的组","Rank duplicate groups",
                "执行全面或深度扫描后，按重复组冗余 waste 降序。右键「查看完全重复组」核对内容摘要相同的文件。每个成员都显示整组多余副本的源文件体积，每组只计一次。还要逐一检查导入参数、用途和地址。",
                "Run a Full or Deep scan, then sort by waste. Right-click Identical to inspect files with matching content hashes. Each member shows the source bytes of all extra copies in its group. Count each group once. Compare import settings, usage and addresses.",
                "duplicate:true sort:-waste");
            Add("similar","区分同名和相似内容","Compare names and similarity",
                "打开「扫描设置 → 感知相似图和相似结构」后重新扫描。右键「相似项」查看图片指纹或材质、预制体结构接近的资源。右键「同名」只比较名字。勾选后切到对比视图逐项核实。",
                "Enable Image and structural similarity under Scanning and rescan. Right-click Similar to review image fingerprints or normalized material and prefab structures. Same name compares names alone. Check files and switch to Compare to review them side by side.",
                "similar:>0 sort:-similar",tip);
            Add("choose","勾选重复副本","Check extra copies",
                "先清空已有勾选，确保筛选结果包含整组，再用「批量选择 → 重复项，保留每组最高引用」。它只改变勾选状态。使用「仅查看已选」核对范围。引用最高的文件也可能不适合保留，例如它只用于旧版本。",
                "Clear previous checks and include every member in the results. Choose Select → Duplicates except most referenced. This changes checkboxes only. Use Show checked to review the set. A highly referenced file may belong to an obsolete version.");
            Add("replace","替换预览何时会写入","When replacement writes files",
                "一次处理一组。单击要保留的文件，勾选其余完全重复项，再点「替换预览」。核对 GUID 映射和引用来源后再确认。确认会备份并改写兼容的 YAML 引用，保留重复源文件。导入参数、本地 ID 或引用来源不兼容会阻止替换。字符串和动态路径仍需手动核对。",
                "Work on one group at a time. Click the file to keep, check its identical copies and click Replace. Review the GUID mapping and owners. Confirmation backs up and rewrites compatible YAML references. The original copies remain. Incompatible import settings, local IDs or owners block replacement. Check strings and dynamic paths manually.",kind:risk);

            Topic(GuideTopic.Modules,"扩展与资源包","Extensions and bundles");
            Add("extensions","为项目选择分析模块","Choose adapters for your project",
                "到「设置 → 可选扩展」分别设置 YooAsset、HybridCLR 和 Addressables。自动检测适合跨项目使用。强制启用会报告缺少的依赖，关闭会跳过分析。安装或更改框架后点「重新检测」，保存设置并重新深度扫描。",
                "In Settings → Extensions, choose a mode for YooAsset, HybridCLR and Addressables independently. Auto works across projects. Require reports missing dependencies. Off skips analysis. After framework changes, click Detect again, save settings and run a new Deep scan.");
            Add("packs","找出跨包共享和依赖","Inspect shared files and bundle dependencies",
                "在「资源包」按包名搜索，按包体积、资源数、依赖包数、重复文件体积或包名排序。箭头后是依赖包。点包行看成员，点「查看跨包资源」查多包共享。重复体积按源文件计算，实际发布体积还受压缩和构建方式影响。",
                "In Bundles, search by name and sort by bytes, asset count, dependency count, shared bytes or name. Dependencies follow the arrow. Click a row for members or Multi-bundle for shared files. Shared bytes use source sizes. Build layout and compression affect shipped sizes.");
            Add("yoo","核对 YooAsset 与 Addressables","Check YooAsset and Addressables",
                "YooAsset 使用项目已安装的收集 API，按最长收集路径匹配分组。Addressables 读取分组条目。用「列设置 → 资源包」查看包名、分组、标签、资源地址和打包大小。导入构建报告后增量扫描，优先看最近导入的数据。没有报告时分包由规则推导。",
                "YooAsset uses installed collection APIs and matches the longest collector path. Addressables reads group entries. Choose Columns → Bundle for package, group, tags, address and packed bytes. Update after importing a build. The latest import takes precedence over rule-based estimates.",
                "packed:>0 sort:-packed top:50");
            Add("hybrid","确认 HybridCLR 保护范围","Check HybridCLR coverage",
                "检查热更新程序集与 AOT 列表对应的资源是否被保护。分析器读取配置，不会反编译 DLL。对热更代码里拼接的地址，补充加载规则、显式入口或运行记录。到「分析覆盖」检查遗漏。",
                "Check protection for assets matching hot-update assemblies and AOT lists. The adapter reads configuration without decompiling DLLs. Cover generated addresses with loader rules, explicit roots or traces. Check Coverage for omissions.",kind:tip);
            Add("limits","扩展的权限和覆盖限制","Understand extension access",
                "这些开关只控制分析。强制模块缺失或已安装的框架被关闭时，清理会受限。自定义收集器和 IAssetAnalyzerExtension 会在编辑器进程中运行，只在可信项目中启用可信实现。",
                "These switches control analysis only. Missing required modules or disabling an installed framework can lock cleanup. Custom collectors and IAssetAnalyzerExtension run inside the editor process. Use only trusted implementations and projects.",kind:risk);

            Topic(GuideTopic.History,"报告与历史","Reports and history");
            Add("import","导入记录并更新索引","Import and update",
                "在「历史报告」导入 AssetTrace 运行记录 JSON 或构建报告，再点「增量」。构建支持 Assets 中可识别的 .buildreport、YooAsset 或本工具的构建 JSON，以及部分 Addressables 布局。点击「刷新报告」可重新读取列表。",
                "In History, import an AssetTrace JSON file or a build report, then click Update. Supported inputs include recognized .buildreport files under Assets, YooAsset or analyzer build JSON and some Addressables layouts. Refresh reloads the list.");
            Add("snapshot","对比两个版本","Compare two revisions",
                "改动前点「保存扫描快照」。改动后重新扫描，在「选择比较基准」下点击旧快照。查看文件数、体积和候选数的变化，点击变化类别定位资源。已移除项单独列出。快照只保存分析数据，无法用来恢复资源。",
                "Click Snapshot before edits. Rescan after edits, then choose the older snapshot as the baseline. Compare file counts, bytes and candidates. Click a change category to inspect files. Removed entries appear separately. Snapshots contain analysis data only and cannot restore assets.");
            Add("export","导出给同事复核","Export for review",
                "点「导出报告」，选择 CSV、JSON、TXT 或 HTML 和导出范围。导出筛选结果前检查目录、子集与 Top 限制，导出已选项前检查勾选数。报告可能含项目路径和匹配依据，对外共享前请核对。",
                "Use Export to choose CSV, JSON, TXT or HTML and a scope. Check the folder, subset and Top limit for Results, or confirm the checked count for Checked. Review paths and evidence before sharing reports.",kind:tip);
            Add("observe","播放观察和真实加载","Observe scenes and record loads",
                "在「可选扩展」启用 Play Mode 场景依赖观察。每两秒观察一次，每次运行同一路径只记一次，退出播放时保存。需要准确次数时，在加载器中记录成功和失败。没有记录的资源可能只是尚未跑到。",
                "Enable Play Mode scene observations in Extensions. Dependencies are sampled every two seconds, once per path per run, and saved on exit. Instrument your loader for actual successes and failures. Missing observations can mean an untested flow.",
                "loads:>0 OR observed:>0");
            Add("trace","接入设备采样","Capture device data",
                "在授权的开发版本中引用 Zxl.AssetAnalyzer.Runtime。开始时调用 AssetTrace.Reset() 并把 Enabled 设为 true。每次加载完成后在主线程调用 AssetTrace.Record(path, obj, loader, region)。最后调用 Save() 获取文件路径并关闭记录。导入该 JSON 后更新索引。",
                "In an authorized development build, reference Zxl.AssetAnalyzer.Runtime. Call AssetTrace.Reset() and set Enabled to true. After each load, call AssetTrace.Record(path, obj, loader, region) on the main thread. Call Save() for the file path, then disable recording. Import the JSON and update.");
            Add("settings","模板、自动化与本地缓存","Presets, automation and cache",
                "在「设置 → 模板和自动化」应用模块组合或导出设置。导入设置会覆盖本项目的规则、方案、备注和白名单。需要时启用构建前扫描和报告捕获，或复制面板内的 CI 命令。严格模式遇到缺失引用或覆盖缺口会报错。清除索引会保留设置和历史。",
                "In Settings → Presets / CI, apply a framework preset or export settings. Import overwrites rules, presets, notes and Keep marks. Enable build checks and report capture if needed, or copy the CI command there. Strict mode fails on missing references or gaps. Clearing the index retains preferences and history.",kind:risk);

            Topic(GuideTopic.Safety,"安全清理与恢复","Cleanup and recovery");
            Add("impact","先查看影响范围","Review the impact first",
                "先保存可回退的版本。勾选拟处理项，点底部「影响分析」查看集合之外的上游资源。点「查看影响列表」逐项核对，再复查线上配置、跨平台内容和热更新入口。勾选集合可以包含当前列表之外的资源。",
                "Save a recoverable revision. Check the files and click Impact to see owners outside the set. Click Show affected to review them. Check remote configuration, other platforms and hot updates. Checked files may extend beyond the current results.");
            Add("keep","保护仍需使用的资源","Keep files you still need",
                "单个资源在详情里勾选「白名单」，批量则勾选后点「加入白名单」。目录使用「扫描设置 → 保护资源或目录」。保存后重扫。下方条件同时查找白名单和工具锁定的资源。",
                "Check Keep in Info for one asset or use the bottom Keep button for a checked set. For folders, use Scanning → Keep paths. Save and rescan. This query includes both Keep marks and analyzer locks.",
                "keep:true");
            Add("isolate","隔离会移出 Assets","Isolation moves files out of Assets",
                "仅在编辑模式、完整且未过期的深度扫描中处理候选。点「隔离…」核对预览和二次确认。外部依赖、受保护文件、缺失引用或文件变化等会阻止操作。通过检查后，文件和 .meta 移到项目根目录的 AssetAnalyzerBackups~/，保留批次清单。隔离不会释放整盘空间。",
                "Use Edit Mode with a complete, current Deep scan. Check candidates, click Isolate and review both confirmations. External dependencies, protected files, missing references or changed files can block the action. Files and .meta move to AssetAnalyzerBackups~/ at the project root with a batch manifest. They still occupy disk space.",kind:risk);
            Add("restore","恢复单个文件或整个批次","Restore one file or a batch",
                "进入「隔离恢复」，选择隔离或引用替换备份批次。点击文件行恢复单项，或点「恢复整个批次」，检查数量后确认。路径、GUID 或文件内容冲突会中止操作，已恢复的文件会保留。处理冲突后点「刷新批次」重新查看。只使用可信备份。",
                "In Recovery, select an isolation or replacement batch. Click a file to restore one item or Restore batch for all. Review the count and confirm. A path, GUID or content conflict stops the operation. Earlier restores remain. Resolve conflicts and refresh the batch list. Use trusted backups only.");
            Add("purge","永久清理无法撤销","Purging cannot be undone",
                "先验证各平台和动态加载流程，确认不再需要回退。在隔离批次点「永久清理此批次…」并通过两次确认后，仍未恢复的隔离副本及 .meta 将被永久删除，无法再从本工具恢复。此操作不用于替换备份。",
                "Test each platform and dynamic loading flow first. Use Purge this batch only when rollback is no longer needed. Both confirmations permanently delete unrestored isolated copies and their metadata. The analyzer cannot recover them afterward. Replacement backups are excluded.",kind:risk);

            Topic(GuideTopic.Display,"显示性能","Display performance");
            Add("modes","按项目选择滚动模式","Choose a scrolling preset",
                "在「设置 → 显示性能」切换。大量模型或预制体优先试极速，日常用均衡，需要更积极地补齐预览时选高清。选项即时生效，无需重新扫描。点「保存设置」保留偏好，点「恢复默认显示选项」回到均衡。",
                "Open Settings → Display. Try Fast for many models or prefabs, Balanced for daily browsing and High quality for more aggressive preview loading. Changes apply immediately without a scan. Save settings to retain them or Reset display to return to Balanced.");
            Add("budget","调节预览请求和预算","Adjust preview loading",
                "修改选项会进入自定义。极速、均衡、高清每次更新最多请求 1、3、5 项，预算分别为 2、4、6 毫秒。滚动时延迟加载可在停下 260、150、75 毫秒后补图。若仍卡顿，先降低请求数并延长等待，必要时关闭预览。",
                "Changing an option selects Custom. Fast, Balanced and High quality allow 1, 3 and 5 requests per update, with budgets of 2, 4 and 6 ms. Deferred loading waits 260, 150 or 75 ms after scrolling. If scrolling stutters, reduce requests, increase the delay or turn off previews.");
            Add("cache","限制缓存占用","Limit the cache",
                "预览缓存上限分别为 96、256、512 条。启用空闲释放后，60 秒无请求会释放本窗口的预览引用。「清空预览缓存」保留索引。视口预留行数越小，需要额外绘制的内容越少。单次 Unity 资源读取仍可能超出预算。",
                "Preview limits are 96, 256 and 512 entries. Idle eviction releases window references after 60 seconds without requests. Clear preview cache retains the index. Fewer extra rows reduce offscreen drawing. One Unity asset load may still exceed the time budget.",kind:tip);

            Topic(GuideTopic.Shortcuts,"快捷操作","Shortcuts");
            Add("guide","在说明中快速定位","Navigate this guide",
                "Ctrl / Command + F 聚焦说明搜索框。输入中英文关键词，点击左侧结果定位小节。按 Esc 或点「清空」返回目录。「当前页面」回到打开说明时的主题，「继续阅读」返回上次保存的位置。点「复制」后，在资源浏览搜索框粘贴示例。",
                "Ctrl / Command + F focuses guide search. Type Chinese or English and click a result to jump to a section. Esc or Clear restores the contents. Context goes to the opening topic. Resume recalls your previous reading position. Click Copy and paste examples into Browse.");
            Add("mouse","单击、双击与右键","Clicks and context menus",
                "单击列表行看详情，双击打开。右键复制路径或 GUID，选择同类资源，查看上游、下游或重复项。右键目录可勾选整个目录或将它设为扫描入口。修改入口后请重新扫描。",
                "Click a row for details and double-click to open. Right-click to copy paths or GUIDs, select similar types, trace links or inspect duplicates. Right-click a folder to check its subtree or add it as a root. Rescan after changing roots.");
            Add("keys","多选与多列排序","Select ranges and sort",
                "Ctrl / Command + 单击切换勾选，Shift + 单击连续勾选。Shift + 单击列头追加排序。拖动列头换序，拖动边界改宽，双击边界自动调宽。若无法改变勾选，先检查「批量选择 → 锁定勾选」。",
                "Ctrl / Command-click toggles checks. Shift-click checks a range. Shift-click a column header to add a sort key. Drag headers to reorder. Drag or double-click borders to resize or fit. If checks are frozen, check Select → Lock.");
            Add("drag","从 Project 直接进入","Start in the Project window",
                "建立索引后，将 Assets 下的资源或目录拖入窗口可限定范围，支持多选。无索引时会先扫描并定位首项。也可在 Project 右键 Asset Analyzer → Inspect selection 或 Find references。",
                "With an index, drag one or more Assets files or folders into the analyzer to narrow the results. Without an index, it scans and focuses the first path. In Project, right-click Asset Analyzer → Inspect selection or Find references.");

            Topic(GuideTopic.Troubleshooting,"常见问题","Troubleshooting");
            Add("empty","为什么列表为空","Why is the list empty?",
                "确认已完成扫描。点「去除筛选」，检查隐藏目录、子集和 Top 限制。若有语法错误，先输入单个条件，例如下方示例。扫描中断时仍显示上次完成的索引。",
                "Finish a scan. Click Reset search and check exclusions, subset scope and Top limits. For a syntax error, try one condition such as the example below. Interrupted scans leave the previous completed index in use.",
                "ext:png");
            Add("locked","为什么无法隔离或替换","Why is cleanup disabled?",
                "先退出播放，勾选资源，检查索引是否过期。打开「分析覆盖」处理遗漏的场景、模块和读取错误，再做一次完整深度扫描。隔离还要求都是候选且没有外部依赖。替换需选择兼容的完全重复项。",
                "Exit Play Mode, check files and look for a stale index. Resolve missing scenes, adapters and read failures in Coverage. Run a complete Deep scan. Isolation requires candidates without external dependencies. Replacement requires compatible identical files.");
            Add("unknown","内存或包体积为什么是横线","Why are sizes missing?",
                "横线代表未知。原生内存需要对象检查和采样，设备数据需要加载记录，打包大小需要可识别的构建数据。部分报告只提供整包信息。导入后增量扫描，仍缺失时核对报告内路径。",
                "A dash means unknown. Native memory requires inspection and sampling. Device values need load records. Packed size needs recognized build data. Some reports contain only bundle totals. Update after importing and check source paths if values remain missing.");
            Add("stale","索引过期或滚动卡顿","Stale data or slow scrolling",
                "项目变更后先增量扫描。切换平台、入口或扩展后重新深度扫描。怀疑索引损坏时可在「模板和自动化」只清除索引并重扫。滚动卡顿时先试极速并关闭预览。统计含依赖内存时需额外计算共享依赖。",
                "Update after project changes. Run Deep scan after switching targets, roots or adapters. For a damaged index, clear only the index in Presets / CI and rescan. For scrolling issues try Fast with previews off. Deps RAM also requires shared dependency calculations.");
            Add("install","找不到模块或安装冲突","Missing adapters or installation conflicts",
                "重新检测扩展并检查 Unity 控制台。框架版本不同可能影响可读取的内容。UPM 和 UnityPackage 安装方式只选一种，避免重复程序集或 GUID 冲突。移除插件前先处理隔离备份并检查 AssetTrace 引用。",
                "Detect extensions again and check the Unity Console. Framework versions can expose different data. Install either the UPM package or the UnityPackage to avoid duplicate assemblies or GUID conflicts. Review backups and AssetTrace references before removing the tool.",kind:tip);
            return pages;
        }
    }
}
