using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;
using UnityEditor;
using static Zxl.AssetAnalyzer.Lang;

namespace Zxl.AssetAnalyzer
{
    internal sealed partial class AnalyzerWindow
    {
        Module[] modules;
        int tab,template,rulePage,scopePage;
        const int SettingsPageSize=8;
        static readonly string[] SettingsEn={"Extensions","Scanning","Load rules","Regions","Presets / CI","Display"};
        static readonly string[] SettingsCn={"可选扩展","扫描设置","动态加载规则","地区与平台","模板和自动化","显示性能"};
        static readonly string[] ModeCn={"极速","均衡","高清","自定义"},ModeEn={"Fast","Balanced","High quality","Custom"};
        static readonly string[] ModuleCn={"自动检测","强制启用","关闭"},ModuleEn={"Auto","Require","Off"};
        static readonly string[] Platforms={"Active","Standalone","Android","iPhone","WebGL"};
        static readonly string[] Templates={"Auto","Unity","YooAsset","HybridCLR","YooAsset + HybridCLR","Addressables"};
        void ReleaseSettings() { modules=null; }
        void SettingsPager(ref int current,int count)
        {
            int pages=Math.Max(1,(count+SettingsPageSize-1)/SettingsPageSize);
            int next=Mathf.Clamp(current,0,pages-1);
            if(pages>1)
            {
                EditorGUILayout.BeginHorizontal(EditorStyles.toolbar);
                using(new EditorGUI.DisabledScope(next==0)) if(B("‹",36)) --next;
                GUILayout.Label((current+1)+" / "+pages+"   ·   "+count);
                using(new EditorGUI.DisabledScope(next>=pages-1)) if(B("›",36)) ++next;
                EditorGUILayout.EndHorizontal();
            }
            if(next!=current) {current=next;settingsScroll=Vector2.zero;GUI.FocusControl(null);}
        }
        void DisplaySettings()
        {
            Section(L("滚动与缩略图","Scrolling and thumbnails"));
            var d=Display;
            int preset=GUILayout.Toolbar(d.mode,en?ModeEn:ModeCn);
            if(preset!=d.mode) {d.Set(preset);previews.Clear();}
            Label(L("极速减少预取，均衡适合日常浏览，高清会更积极地请求 Unity 预览。更改下方选项将转为自定义。","Fast limits prefetch. Balanced is the default. High quality requests more Unity previews. Editing an option selects Custom."));
            EditorGUI.BeginChangeCheck();
            d.overscan=EditorGUILayout.IntSlider(L("视口上下预留行数","Extra rows above and below"),d.overscan,0,8);
            d.previews=EditorGUILayout.Toggle(L("加载缩略图和详情预览","Load thumbnails and detail previews"),d.previews);
            using(new EditorGUI.DisabledScope(!d.previews))
            {
                d.defer=EditorGUILayout.Toggle(L("滚动时延迟加载","Defer during scrolling"),d.defer);
                using(new EditorGUI.DisabledScope(!d.defer))
                    d.delay=EditorGUILayout.IntSlider(L("停止滚动后等待 (ms)","Delay after scrolling (ms)"),d.delay,0,500);
                d.requests=EditorGUILayout.IntSlider(L("每次更新最多请求数","Requests per update"),d.requests,1,10);
                d.milliseconds=EditorGUILayout.IntSlider(L("每次更新预览预算 (ms)","Preview budget per update (ms)"),d.milliseconds,1,12);
                d.thumbnails=EditorGUILayout.IntSlider(L("预览缓存条数上限","Preview cache limit"),d.thumbnails,64,1024);
                d.evictIdle=EditorGUILayout.Toggle(L("空闲 60 秒释放预览引用","Drop references after 60 s idle"),d.evictIdle);
            }
            if(EditorGUI.EndChangeCheck()) {d.mode=3;d.Normalize();previews.Clear();}
            Label(L("已缓存预览条目 ","Cached entries ")+previews.Count+" / "+d.thumbnails);
            Label(L("显示选项即时生效，不影响索引。单个 Unity 资源读取可能超过预算。关闭预览后仍保留类型图标。","Display settings apply immediately and leave the index unchanged. One Unity load may exceed the budget. Type icons remain when previews are disabled."));
            EditorGUILayout.BeginHorizontal();
            if(B(L("清空预览缓存","Clear preview cache"))) previews.Clear();
            if(B(L("恢复默认显示选项","Reset display"))) {prefs.display=new DisplayOptions();previews.Clear();}
            EditorGUILayout.EndHorizontal();
        }
        void Settings()
        {
            int nextTab=GUILayout.Toolbar(tab,en?SettingsEn:SettingsCn);
            if(nextTab!=tab) {tab=nextTab;settingsScroll=Vector2.zero;GUI.FocusControl(null);}
            if(tab==2) SettingsPager(ref rulePage,Opt.rules.Count);
            if(tab==3) SettingsPager(ref scopePage,Opt.scopes.Count);
            settingsScroll=EditorGUILayout.BeginScrollView(settingsScroll);
            float width=EditorGUIUtility.labelWidth; EditorGUIUtility.labelWidth=310;
            if(tab!=5) EditorGUI.BeginChangeCheck();
            if(tab==5) DisplaySettings();
            else if(tab==0)
            {
                Section(L("第三方扩展","Optional extensions"));
                if(modules==null) modules=Modules.Detect(Opt);
                Mode ModuleRow(Module m,Mode mode)
                {
                    EditorGUILayout.BeginHorizontal(EditorStyles.helpBox);
                    GUILayout.Label(m.name,Header,GUILayout.Width(172));
                    GUILayout.Label(m.installed?m.version:L("未安装","Not installed"),GUILayout.Width(160));
                    Mode next=(Mode)EditorGUILayout.Popup((int)mode,en?ModuleEn:ModuleCn,GUILayout.Width(156));
                    GUILayout.Label(next==Mode.Off?L("已关闭","Off"):m.installed?L("检测到框架","Detected"):next==Mode.On?L("缺少依赖","Missing"):L("跳过","Skip"));
                    EditorGUILayout.EndHorizontal();return next;
                }
                Opt.yoo=ModuleRow(modules[0],Opt.yoo);Opt.hybrid=ModuleRow(modules[1],Opt.hybrid);Opt.addressables=ModuleRow(modules[2],Opt.addressables);
                if(B(L("重新检测","Detect again"))) modules=null;
                EditorGUILayout.HelpBox(L("仅控制分析。不会安装、卸载、修复或打包框架。关闭已安装的框架会标记覆盖不足并锁定清理。","These switches control analysis only. Disabling an installed adapter limits coverage and locks cleanup."),MessageType.Info);
                Section(L("内置模块","Built in"));
                Opt.includeResources=EditorGUILayout.Toggle("Resources",Opt.includeResources);
                Opt.streaming=EditorGUILayout.Toggle("StreamingAssets",Opt.streaming);
                Opt.nativeBundles=EditorGUILayout.Toggle("AssetBundle",Opt.nativeBundles);
                Opt.scripts=EditorGUILayout.Toggle(L("C# 常量及调用","C# calls and constants"),Opt.scripts);
                Opt.configs=EditorGUILayout.Toggle(L("配置文件和序列化路径","Config files and paths"),Opt.configs);
                Opt.custom=EditorGUILayout.Toggle(L("自定义调用和扩展","Custom rules and extensions"),Opt.custom);
                Opt.recordPlay=EditorGUILayout.Toggle(L("Play Mode 场景依赖观察","Observe Play Mode scene dependencies"),Opt.recordPlay);
                Label(L("每两秒观察已加载场景的依赖，每次运行每个路径记录一次。不会把观察次数当成加载次数。准确次数需要在加载完成处调用 AssetTrace.Record。","Scene dependency observations are sampled every two seconds, once per path per run. Use AssetTrace.Record after loads for counts."));
            }
            else if(tab==1)
            {
                Section(L("入口与保护目录","Roots and protections"));
                Label(L("路径从 Assets 开始，多个值用分号分隔。排除目录仅隐藏结果，仍然参与引用分析。","Use semicolon-delimited Assets paths. Exclusions hide rows, retaining dependency evidence."));
                Opt.allScenes=EditorGUILayout.Toggle(L("使用全部场景作为入口","Use all scenes as roots"),Opt.allScenes);
                Opt.roots=EditorGUILayout.TextField(L("额外入口","Additional roots"),Opt.roots);
                Opt.history=EditorGUILayout.TextField(L("历史内容","History roots"),Opt.history);
                Opt.exclude=EditorGUILayout.TextField(L("隐藏并保护","Excluded"),Opt.exclude);
                Opt.protectedPaths=EditorGUILayout.TextField(L("保护资源或目录","Keep paths"),Opt.protectedPaths);
                Opt.extensions=EditorGUILayout.TextField(L("文本配置扩展名","Text formats"),Opt.extensions);
                Section(L("性能和测量","Performance and measurements"));
                Opt.watch=EditorGUILayout.Toggle(L("项目变化时标记过期","Mark stale on project changes"),Opt.watch);
                Opt.inspectObjects=EditorGUILayout.Toggle(L("加载资源检查导入参数","Inspect asset objects"),Opt.inspectObjects);
                Opt.sampleNative=EditorGUILayout.Toggle(L("编辑器原生对象内存采样","Editor native samples"),Opt.sampleNative);
                Opt.similarity=EditorGUILayout.Toggle(L("感知相似图和相似结构","Image and structural similarity"),Opt.similarity);
                var opts=Platforms;
                Opt.platform=opts[EditorGUILayout.Popup(L("纹理估算平台","Texture platform"),Math.Max(0,Array.IndexOf(opts,Opt.platform)),opts)];
                Opt.budgetMs=EditorGUILayout.IntSlider(L("主线程分帧预算 (ms)","Frame budget (ms)"),Opt.budgetMs,2,50);
                Opt.maxTextMB=EditorGUILayout.IntSlider(L("单个文本读取上限 (MB)","Max text MB"),Opt.maxTextMB,1,256);
                Opt.largeTexture=Math.Max(1,EditorGUILayout.IntField(L("大纹理尺寸","Large texture"),Opt.largeTexture));
                Opt.highTriangles=Math.Max(1,EditorGUILayout.IntField(L("高面数","High triangle count"),Opt.highTriangles));
                Label(L("预估内存包括可读贴图的估计副本。显存与内存存在交集。编辑器采样只测主对象。≥ 为可估算部分，— 为未知。","Estimates include readable texture copies. GPU and memory estimates overlap. Editor sampling measures the main object. ≥ means partial, — means unknown."));
            }
            else if(tab==2)
            {
                Section(L("自定义加载方法","Loader rules"));
                Label(L("填写方法全名或末尾部分，参数编号从 0 开始。也可用正则第一个捕获组提取路径。","Match full method or suffix. Argument index starts at zero. Regex uses the first capture group."));
                int first=rulePage*SettingsPageSize;
                int remove=-1;
                for(int i=first;i<Math.Min(first+SettingsPageSize,Opt.rules.Count);i++)
                {
                    var r=Opt.rules[i];
                    EditorGUILayout.BeginVertical(EditorStyles.helpBox);
                    r.method=EditorGUILayout.TextField(L("加载方法","Loader"),r.method);
                    r.argument=Math.Max(0,EditorGUILayout.IntField(L("路径参数序号","Argument"),r.argument));
                    r.directory=EditorGUILayout.TextField(L("默认目录","Directory"),r.directory);
                    r.extension=EditorGUILayout.TextField(L("扩展名，含点","Extension including dot"),r.extension);
                    r.type=EditorGUILayout.TextField(L("资源类型，可留空","Type (optional)"),r.type);
                    r.pattern=EditorGUILayout.TextField(L("附加正则表达式","Additional regex"),r.pattern);
                    if(B(L("移除规则","Remove"))) remove=i;
                    EditorGUILayout.EndVertical();
                }
                if(remove>=0) {Opt.rules.RemoveAt(remove);MarkStale();GUI.FocusControl(null);}
                if(B(L("+ 新增加载规则","+ Add rule")))
                {
                    rulePage=Opt.rules.Count/SettingsPageSize;
                    Opt.rules.Add(new Rule{method="UIManager.Open",directory="Assets/UI",extension=".prefab"});
                    MarkStale();settingsScroll.y=100000;GUI.FocusControl(null);
                }
            }
            else if(tab==3)
            {
                Section(L("按地区、平台或版本划分入口","Regions, platforms or versions"));
                Label(L("通过目录、资源或配置字段指定分组。扫描也会识别序列化配置中的 region 和 platform。","Assign a group by root or config field. Serialized region/platform fields are also recognized."));
                int first=scopePage*SettingsPageSize;
                int remove=-1;
                for(int i=first;i<Math.Min(first+SettingsPageSize,Opt.scopes.Count);i++)
                {
                    var s=Opt.scopes[i];
                    EditorGUILayout.BeginVertical(EditorStyles.helpBox);
                    s.region=EditorGUILayout.TextField(L("地区或版本","Region / version"),s.region);
                    s.platform=EditorGUILayout.TextField(L("平台","Platform"),s.platform);
                    s.roots=EditorGUILayout.TextField(L("入口路径","Roots"),s.roots);
                    s.field=EditorGUILayout.TextField(L("配置字段","Config key"),s.field);
                    if(B(L("移除分组","Remove"))) remove=i;
                    EditorGUILayout.EndVertical();
                }
                if(remove>=0) {Opt.scopes.RemoveAt(remove);MarkStale();GUI.FocusControl(null);}
                if(B(L("+ 新增分组","+ Add scope")))
                {
                    scopePage=Opt.scopes.Count/SettingsPageSize;
                    Opt.scopes.Add(new Scope());
                    MarkStale();settingsScroll.y=100000;GUI.FocusControl(null);
                }
            }
            else
            {
                Section(L("预设框架组合","Framework preset"));
                template=EditorGUILayout.Popup(template,Templates);
                if(B(L("应用模块组合","Apply modules")))
                {
                    Opt.yoo=template==0?Mode.Auto:template==2||template==4?Mode.On:Mode.Off;
                    Opt.hybrid=template==0?Mode.Auto:template==3||template==4?Mode.On:Mode.Off;
                    Opt.addressables=template==0?Mode.Auto:template==5?Mode.On:Mode.Off;
                    MarkStale();
                }
                EditorGUILayout.BeginHorizontal();
                if(B(L("导出设置及方案","Export settings"))) Run(()=>{
                    Save();string p=EditorUtility.SaveFilePanel("Export","","AssetAnalyzer","json");
                    if(p!="") Store.Write(p,prefs);
                });
                if(B(L("导入设置及方案","Import settings"))) Run(()=>{
                    string p=EditorUtility.OpenFilePanel("Import","","json");
                    if(p!="" && Confirm("Import",L("覆盖扫描规则、方案、备注和白名单？","Replace local settings, presets and marks?")))
                    {
                        var file=Store.Read<Preferences>(p);
                        if(file?.options==null || file.marks==null || file.presets==null || file.options.rules==null || file.options.scopes==null)
                            throw new InvalidDataException("Invalid preferences");
                        var l=string.IsNullOrEmpty(file.layout)?new Layout():JsonUtility.FromJson<Layout>(file.layout);
                        if(l?.visible==null || l.sorts==null || l.keys==null || l.widths==null) throw new InvalidDataException("Invalid layout");
                        file.NormalizeDisplay();
                        prefs=file;en=prefs.english;layout=l;query=file.query??"";data?.Wire(prefs);
                        MarkStale();rulePage=scopePage=0;RefreshDisplay();Save();Filter();Recount();
                    }
                });
                if(B(L("恢复扫描默认值","Reset scan rules")) && Confirm("Reset",L("重置规则？","Reset rules?"))) {prefs.options=new Options();MarkStale();rulePage=scopePage=0;modules=null;}
                EditorGUILayout.EndHorizontal();
                Section("CI");
                Opt.preflight=EditorGUILayout.Toggle(L("构建前扫描并记录构建报告","Scan before build and capture report"),Opt.preflight);
                EditorGUILayout.SelectableLabel("-batchmode -quit -projectPath <project> -executeMethod Zxl.AssetAnalyzer.AnalyzerCLI.Run -assetAnalyzerStrict");
                Label(L("严格模式会在缺少引用或扫描覆盖不足时返回错误。","Strict mode fails on missing references or coverage gaps."));
                Section(L("本地缓存","Local cache"));
                Label(Store.Cache+"   ·   "+Store.Config);
                if(B(L("清除索引缓存（保留设置及历史）","Clear cached index only")) && Confirm("Clear",Store.Cache))
                {
                    if(File.Exists(Store.Cache)) File.Delete(Store.Cache);
                    data=null;selected=anchor=null;baseline=null;result.Clear();chosen.Clear();summary="";
                    locations.Clear();RefreshDisplay();
                }
            }
            if(tab!=5 && EditorGUI.EndChangeCheck()) MarkStale();
            EditorGUIUtility.labelWidth=width;
            EditorGUILayout.EndScrollView();
            if(B(L("保存设置","Save settings"))) { Save();ShowNotification(new GUIContent(L("已保存","Saved"))); }
        }
    }
}
