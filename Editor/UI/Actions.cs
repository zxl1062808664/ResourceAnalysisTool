using System;
using System.Linq;
using System.Threading.Tasks;
using System.IO;
using System.Collections.Generic;
using UnityEngine;
using UnityEditor;
using static Zxl.AssetAnalyzer.Lang;

namespace Zxl.AssetAnalyzer
{
    internal sealed partial class AnalyzerWindow
    {
        string archivePath;
        Backup archive;
        Index baseline;
        string baselineName;
        bool IsolateReady=>data!=null && !dirty && !data.limited && data.mode==Depth.Deep && !EditorApplication.isPlayingOrWillChangePlaymode;
        void Bottom()
        {
            EditorGUILayout.BeginHorizontal(EditorStyles.helpBox);
            GUILayout.Label(string.IsNullOrEmpty(summary)?L("默认不勾选任何资源","Nothing checked"):summary,Small);
            GUILayout.FlexibleSpace();
            using(new EditorGUI.DisabledScope(chosen.Count==0))
            {
                if(B(L("加入白名单","Keep"),100))
                {
                    foreach(var r in SelectionRows){Mark(r);r.mark.keep=true;}
                    Save();MarkStale();
                }
                if(B(L("影响分析","Impact"),86)) Run(Impact);
                using(new EditorGUI.DisabledScope(!IsolateReady))
                {
                    if(B(L("替换预览","Replace"),94)) Run(Replacement);
                    if(B(L("隔离…","Isolate…"),82)) Run(Isolation);
                }
            }
            EditorGUILayout.EndHorizontal();
        }
        string ImpactText(List<Row> rows)
        {
            var above=Graph.Walk(rows,true);above.ExceptWith(rows);
            return rows.Count+" · "+Text.Bytes(rows.Sum(a=>a.f.size))+"\n"+
                L("受影响的外部资源 ","Affected external assets ")+above.Count+"\n"+
                string.Join("   ",above.GroupBy(r=>r.f.type).Select(g=>g.Key+" × "+g.Count()))+"\n"+
                string.Join("\n",above.Take(10).Select(a=>a.Path))+"\n"+
                (Vault.Block(data,rows)??L("扫描范围内没有外部引用。","No external edges in scan."))+
                "\n"+L("含动态或远程路径的文件 ","Unresolved/remote sources ")+data.rows.Count(r=>r.DynamicRisk)+
                L("\n请核对远程配置、热更和代码拼接，静态扫描可能遗漏这些入口。","\nCheck remote, hot-update and computed references before making changes.");
        }
        void Impact()
        {
            var rows=SelectionRows;
            var all=Graph.Walk(rows,true); all.ExceptWith(rows);
            if(EditorUtility.DisplayDialog(L("影响分析","Impact"),ImpactText(rows),L("查看影响列表","Show affected"),L("关闭","Close")))
                Narrow(all);
        }
        void Invalidate()
        {
            chosen.Clear();locked=false;MarkStale();summary="";selected=null;archive=null;
            RefreshDisplay();
            StartScan(Depth.Deep,false);
        }
        void Isolation()
        {
            var rows=SelectionRows;
            var reason=Vault.Block(data,rows);
            if(reason!=null) {EditorUtility.DisplayDialog("Asset Analyzer",reason,"OK");return;}
            string preview=ImpactText(rows)+"\n"+string.Join("\n",rows.Take(12).Select(r=>r.Path));
            if(!Confirm(L("隔离预览","Isolation preview"),preview))return;
            if(!Confirm(L("从 Assets 移出选中项","Move files out of Assets"),L("确认已检查所有动态加载入口？备份和 .meta 将写到项目根目录下的 ","Have you reviewed all dynamic loaders? Files and metadata go to ")+Vault.Base))return;
            try { Vault.Isolate(data,Opt,rows); } finally { Invalidate(); }
        }
        void Replacement()
        {
            var rows=SelectionRows;
            var keep=selected;
            var preview=Vault.Preview(data,keep,rows);
            string details=L("保留 ","Keep ")+keep.Path+"\n"+
                string.Join("\n",rows.Where(r=>r!=keep).Select(r=>r.f.Name+" · "+r.f.id+" → "+keep.f.id))+
                L("\n将备份并修改以下文件中的序列化引用。原重复文件保留。","\nBack up these owners and rewrite serialized references. Source files stay in place.")+
                "\n"+string.Join("\n",preview.Keys.Take(16).Select(r=>r.Path));
            if(!Confirm(L("替换预览","Replacement preview"),details)) return;
            try { Vault.Replace(data,Opt,keep,rows,preview); } finally { Invalidate(); }
        }
        Lines recoveryLines,historyLines;
        string backupLocation;
        Lines BackupList()
        {
            var lines=new Lines();
            if(archive!=null)
            {
                lines.Heading(archive.batch+" · "+archive.action);
                foreach(var item in archive.files)
                    lines.Add(L("恢复  ·  ","Restore  ·  ")+item.path,()=>Restore(new[]{item}));
                lines.Heading(L("其他批次","Batches"));
            }
            foreach(var path in Vault.Batches())
                lines.Add(Path.GetFileName(path),()=>{
                    archive=Vault.Read(path);archivePath=path;recoveryLines=null;mainScroll=Vector2.zero;
                });
            return lines;
        }
        void Recovery()
        {
            Section(L("隔离批次与引用替换备份","Quarantine and replacement backups"));
            if(backupLocation==null) backupLocation=Path.GetFullPath(Vault.Base);
            Label(backupLocation);
            Label(L("恢复会核对文件、GUID 和原位置。存在冲突则停止，不覆盖其他改动。永久清理只会删除隔离区中的备份。","Restore checks paths, GUIDs and file contents. Purge affects isolated copies only."));
            EditorGUILayout.BeginHorizontal();
            if(B(L("刷新批次","Refresh batches"))) {archive=null;recoveryLines=null;mainScroll=Vector2.zero;}
            if(archive!=null)
            {
                if(B(L("在磁盘中查看","Reveal"))) EditorUtility.RevealInFinder(Path.GetFullPath(archivePath));
                if(B(L("恢复整个批次","Restore batch"))) Run(()=>Restore(archive.files));
                if(archive!=null && archive.action=="isolate" && B(L("永久清理此批次…","Purge this batch…"))) Run(()=>{
                    if(Confirm("Purge",archive.batch+" · "+archive.files.Count) &&
                        EditorUtility.DisplayDialog("Purge",L("永久删除隔离副本和 .meta，无法从本工具恢复。","Permanently erase these backups and metadata. This cannot be undone."),
                            L("永久删除","Delete permanently"),L("取消","Cancel")))
                    { Vault.Purge(archive); archive=null;recoveryLines=null;mainScroll=Vector2.zero; }
                });
            }
            EditorGUILayout.EndHorizontal();
            if(recoveryLines==null) recoveryLines=BackupList();
            recoveryLines.Draw(ref mainScroll,Display.overscan);
        }
        void Restore(IEnumerable<Backup.Item> set)
        {
            if(!Confirm("Restore",archive.batch+" · "+set.Count())) return;
            try { Vault.Restore(archive,set); } finally {Invalidate();}
        }

        void Snapshot()
        {
            Store.Write(Store.History+Store.Stamp+".json",data);
            historyLines=null;
            ShowNotification(new GUIContent(L("已保存快照","Snapshot saved")));
        }
        void ImportTrace()
        {
            string file=EditorUtility.OpenFilePanel("Trace","","json");
            if(file.Length==0) return;
            var f=Store.Read<TraceFile>(file);
            if(f?.events==null || f.events.Count==0 || !Guid.TryParse(f.id,out var guid)) throw new InvalidDataException("Expected AssetTrace JSON");
            Store.Write(Store.Traces+guid.ToString("N")+".json",f);
            historyLines=null;MarkStale();
        }
        void ImportBuild()
        {
            string file=EditorUtility.OpenFilePanel("Build report","","");
            if(file.Length==0) return;
            var report=Reports.ImportBuild(file);
            Store.Write(Store.Builds+Store.Stamp+".json",report);
            ResetReports();MarkStale();
        }
        // Only plain JSON data is read on the worker. GUI objects and the index stay on the editor thread.
        sealed class ReportReader
        {
            internal volatile bool cancelled;
            internal Task<List<string>> task;
            internal List<string> Read(string[] files)
            {
                long? latest=null;
                var list=new List<string>();
                foreach(string file in files)
                {
                    if(cancelled) break;
                    try
                    {
                        var build=Store.Read<BuildData>(file);
                        if(build?.bundles==null) throw new InvalidDataException("Invalid build report");
                        long size=build.bundles.Where(b=>b.bytes>=0).Sum(b=>b.bytes);
                        if(!latest.HasValue) latest=size;
                        long diff=latest.Value-size;
                        list.Add(build.date+"   "+build.source+"   "+build.bundles.Count+"   "+Text.Bytes(size)+"    Δ "+(diff>=0?"+":"−")+Text.Bytes(Math.Abs(diff)));
                    }
                    catch(Exception ex) {list.Add(Path.GetFileName(file)+" · "+ex.GetBaseException().Message);}
                }
                return list;
            }
        }
        ReportReader reports;
        List<string> buildLabels;
        int buildCount;
        void ResetReports()
        {
            if(reports!=null) reports.cancelled=true;
            reports=null;buildLabels=null;historyLines=null;
        }
        void PollReports()
        {
            if(reports==null || !reports.task.IsCompleted) return;
            var task=reports.task;
            reports=null;
            buildLabels=task.IsFaulted?new List<string>{task.Exception.GetBaseException().Message}:task.Result;
            historyLines=null;
            if(page==Page.History) Repaint();
        }
        void History()
        {
            Section(L("报告与采样","Reports and observations"));
            EditorGUILayout.BeginHorizontal();
            if(B(L("导入运行记录","Import trace"))) Run(ImportTrace);
            if(B(L("导入构建报告","Import build"))) Run(ImportBuild);
            using(new EditorGUI.DisabledScope(data==null))
            {
                if(B(L("导出报告","Export"))) ExportMenu();
                if(B(L("保存扫描快照","Snapshot"))) Run(Snapshot);
            }
            if(B(L("刷新报告","Refresh"))) ResetReports();
            EditorGUILayout.EndHorizontal();
            Label(L("导入后请增量扫描。以最近导入的构建为体积来源，历史报告仅作保护依据。","Update after importing. Sizes come from the latest imported build. Older builds provide retention evidence."));
            if(historyLines==null) historyLines=BuildHistory();
            historyLines.Draw(ref mainScroll,Display.overscan);
        }
        Lines BuildHistory()
        {
            if(reports==null && buildLabels==null)
            {
                var files=Store.Files(Store.Builds);
                buildCount=files.Length;
                if(buildCount==0) buildLabels=new List<string>();
                else
                {
                    var reader=new ReportReader();
                    reader.task=Task.Run(()=>reader.Read(files));
                    reports=reader;
                }
            }
            var lines=new Lines();
            lines.Add("Trace × "+Store.Files(Store.Traces).Length+"     Build × "+buildCount);
            lines.Heading(L("选择比较基准","Choose snapshot baseline"));
            foreach(var file in Store.Files(Store.History))
                lines.Add(Path.GetFileNameWithoutExtension(file),()=>{
                    baseline=Store.Load(prefs,file);baselineName=file;historyLines=null;
                    if(data!=null && baseline!=null)
                    {
                        Graph.Compare(data,baseline);rowCache.Clear();detailLines=null;Filter();
                    }
                });
            if(data!=null && baseline!=null)
            {
                lines.Heading(Path.GetFileNameWithoutExtension(baselineName)+"  →  "+data.date);
                void Diff(string title,Func<Index,long> fn)
                {
                    long a=fn(baseline),b=fn(data);
                    lines.Add(title+"    "+a.ToString("N0")+"    →    "+b.ToString("N0")+"    Δ "+(b-a).ToString("+#,0;-#,0;0"));
                }
                Diff(L("文件数","Files"),s=>s.rows.Count); Diff(L("源文件字节","Source bytes"),s=>s.rows.Sum(r=>r.f.size));
                Diff(L("候选数","Candidates"),s=>s.rows.Count(r=>r.Candidate));Diff(L("同内容","Duplicate members"),s=>s.rows.Count(a=>a.Duplicate));
                Diff(L("缺失引用","Missing"),s=>s.rows.Sum(r=>r.missing));
                foreach(var g in data.rows.GroupBy(r=>r.change)) lines.Add(g.Key+" · "+g.Count(),()=>Narrow(g));
                lines.Heading(L("已移除","Removed")+" · "+data.removed.Count);
                foreach(string s in data.removed) lines.Add(s);
            }
            lines.Heading(L("构建报告","Build reports"));
            if(buildLabels==null) lines.Add(L("正在读取构建摘要…","Reading build summaries…"));
            else foreach(string label in buildLabels) lines.Add(label);
            return lines;
        }
    }
}
