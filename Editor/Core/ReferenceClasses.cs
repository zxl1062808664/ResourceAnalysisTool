using System;
using System.Linq;
using static Zxl.AssetAnalyzer.Lang;

namespace Zxl.AssetAnalyzer
{
    // Usage is a priority for the legacy reachability and cleanup rules. Keep independent
    // source facts, so e.g. a protected editor script can still provide editor-only evidence.
    [Flags] internal enum ReferenceFacts
    {
        None=0, Historic=1, Editor=2, Collected=4, Possible=8, Confirmed=16, Unknown=32
    }

    internal enum ReferenceCoverage { Unavailable, Ready, Stale, NeedDeep, Gap, Skipped, RulesDisabled }

    internal static class ReferenceClasses
    {
        // Stable IDs are also the JSON values and language-independent query operands.
        internal const string Strict="Unreferenced", Zero="Zero", Isolated="Isolated",
            Historic="Historic", EditorOnly="Editor", Collected="Collected", Possible="Possible",
            Confirmed="Confirmed", Unknown="Unknown";
        internal static readonly string[] All={Strict,Zero,Isolated,Historic,EditorOnly,Collected,Possible,Confirmed,Unknown};
        internal const string Textures="(t:Texture OR t:=Sprite) strict:true sort:-memory,-size";

        internal static string Label(string id)
        {
            switch(id)
            {
                case Strict:return L("完全无引用","Unreferenced");
                case Zero:return L("零直接引用","Zero incoming");
                case Isolated:return L("孤立引用","Isolated");
                case Historic:return L("仅历史引用","History only");
                case EditorOnly:return L("仅编辑器引用","Editor only");
                case Collected:return L("仅收集未使用","Collected only");
                case Possible:return L("疑似动态引用","Possible dynamic");
                case Confirmed:return L("确认有引用","Confirmed");
                default:return L("无法判断","Unknown");
            }
        }
        internal static string Filter(string id)
        {
            if(id==Strict) return "strict:true sort:-size";
            if(id==Zero) return "ref:0 sort:-size";
            return "category:="+id+(id==Isolated?" sort:island,-size":" sort:-size");
        }

        internal static ReferenceFacts Signal(Usage state)
        {
            switch(state)
            {
                case Usage.Historic:return ReferenceFacts.Historic;
                case Usage.Editor:return ReferenceFacts.Editor;
                case Usage.Collected:return ReferenceFacts.Collected;
                case Usage.Possible:return ReferenceFacts.Possible;
                case Usage.Unknown:return ReferenceFacts.Unknown;
                case Usage.Root:case Usage.Indirect:case Usage.Dynamic:case Usage.Observed:case Usage.Loaded:
                    return ReferenceFacts.Confirmed;
                default:return ReferenceFacts.None;
            }
        }

        internal static void Classify(Index index,bool stale=false)
        {
            index.referenceCoverage=stale?ReferenceCoverage.Stale:
                index.mode!=Depth.Deep?ReferenceCoverage.NeedDeep:
                index.limited || index.gaps.Count!=0?ReferenceCoverage.Gap:
                index.skippedRules?ReferenceCoverage.RulesDisabled:
                index.rows.Any(r=>r.incomplete || r.f.failed)?ReferenceCoverage.Skipped:ReferenceCoverage.Ready;
            foreach(var r in index.rows)
            {
                r.category=Decide(r,index.referenceCoverage);
                r.potential=index.referenceCoverage!=ReferenceCoverage.Ready?-1:r.Strict?r.f.size:0;
            }
        }
        static string Decide(Row r,ReferenceCoverage coverage)
        {
            if(coverage==ReferenceCoverage.Stale || r.incomplete || r.f.failed) return Unknown;
            var facts=r.referenceFacts;
            if(r.loads>0 || r.observations>0 || (facts&ReferenceFacts.Confirmed)!=0) return Confirmed;
            if((facts&ReferenceFacts.Possible)!=0 || r.failures>0) return Possible;
            if(coverage!=ReferenceCoverage.Ready && coverage!=ReferenceCoverage.Skipped) return Unknown;
            if(r.packed>=0 || r.bundles.Count>0 || !string.IsNullOrEmpty(r.f.bundle) ||
                !string.IsNullOrEmpty(r.package) || !string.IsNullOrEmpty(r.collector) ||
                !string.IsNullOrEmpty(r.address) || !string.IsNullOrEmpty(r.group)) facts|=ReferenceFacts.Collected;
            // An "only" label must not discard conflicting evidence.
            if(facts==ReferenceFacts.Historic) return Historic;
            if(facts==ReferenceFacts.Editor) return EditorOnly;
            if(facts==ReferenceFacts.Collected) return Collected;
            if(facts!=ReferenceFacts.None || !r.Candidate || r.mark?.keep==true || !string.IsNullOrEmpty(r.assembly))
                return Unknown;
            if(r.prev.Count>0)
                return r.island>0 && r.prev.All(owner=>owner.Candidate && owner.island==r.island)?Isolated:Unknown;
            if(coverage!=ReferenceCoverage.Ready) return Unknown;
            if(r.indirect!=0 || r.cycle || r.depth>=0 || !string.IsNullOrEmpty(r.parent) ||
                r.evidence.Count!=0 || r.issues.Count!=0 || r.missing!=0 || r.f.warnings.Count!=0 ||
                r.scopes.Count!=0 || !string.IsNullOrEmpty(r.tags) || r.device>=0 ||
                !string.IsNullOrEmpty(r.first) || !string.IsNullOrEmpty(r.last) ||
                string.IsNullOrEmpty(r.f.hash) || string.IsNullOrEmpty(r.f.id)) return Zero;
            return Strict;
        }

        internal static string CoverageText(ReferenceCoverage coverage)
        {
            switch(coverage)
            {
                case ReferenceCoverage.Stale:return L("索引待刷新。请更新或重新深度扫描。","Stale index. Update or run a new Deep scan.");
                case ReferenceCoverage.NeedDeep:return L("请先完成深度扫描。","Complete a Deep scan first.");
                case ReferenceCoverage.Gap:return L("扫描存在覆盖缺口，请在「分析覆盖」中处理。","Resolve the gaps listed under Coverage.");
                case ReferenceCoverage.RulesDisabled:return L("自定义调用或扩展未分析。请核对「设置 → 可选扩展」。","Custom loaders or extensions were skipped. Review Settings → Extensions.");
                case ReferenceCoverage.Skipped:return L("存在未完整读取的文件。请在「分析覆盖」中查看原因并处理后重扫。","Some files were not fully inspected. Check Coverage and rescan.");
                case ReferenceCoverage.Ready:return L("仅限本次扫描和已导入记录。可释放空间按源文件估算，隔离不会释放磁盘空间。",
                    "Based on this scan and imported records. Potential uses source sizes. Isolation keeps the bytes on disk.");
                default:return L("请更新索引以获取引用分类。","Update the index to classify references.");
            }
        }

        internal static string Explain(Row r,ReferenceCoverage coverage)
        {
            switch(r.category)
            {
                case Strict:return L("直接、间接来源均为 0。未找到入口、收集、构建、加载、保护或风险记录。仍需核对远程配置与运行时拼接。",
                    "No incoming files, entry path, collection, build, load, protection or warning was found. Review remote and generated paths.");
                case Zero:return L("没有直接来源，但存在提示或证据不足。请核对诊断和依据。","No direct owners. Warnings or limited evidence prevent a strict match.");
                case Isolated:return L("直接来源都属于同一组不可达候选。请先查看上游并一起核对整组。","All direct owners are candidates in this island. Review the group together.");
                case Historic:return L("仅沿历史场景或历史目录可达。核对旧版本用途。","Only historical roots reach this asset. Check older releases.");
                case EditorOnly:return L("仅发现编辑器来源。检查工具、导入和构建流程。","Only editor evidence. Check tools, importers and build scripts.");
                case Collected:return L("发现收集、特殊目录、分包或构建依据，未找到明确调用。仍可能在运行时加载。","Collection, bundle or build evidence only. Runtime loads are still possible.");
                case Possible:return L("发现模糊匹配、动态路径或失败记录。检查调用和地址。","Check ambiguous matches, dynamic paths and failed loads.");
                case Confirmed:return L("已识别入口、可达依赖、明确加载目标或运行记录。直接引用为零也可能有这些依据。","An entry, dependency, resolved load or runtime record exists, even if there are no direct owners.");
                default:
                    if(r.incomplete || r.f.failed) return L("未完整读取该文件。请检查诊断后重扫。","Inspection was incomplete. Resolve diagnostics and rescan.");
                    if(coverage!=ReferenceCoverage.Ready) return CoverageText(coverage);
                    if(r.hardLock || r.mark?.keep==true || r.state==Usage.Protected)
                        return L("文件受保护。保护标记本身不能证明有引用。","Protected. Protection alone does not establish usage.");
                    return L("证据混合或不足，无法归入单一类别。请核对来源。","Mixed or insufficient evidence. Review the sources.");
            }
        }
    }

    internal sealed class ReferenceTotals
    {
        internal int count,unknown;
        internal long bytes,memory,potential;
        internal void Add(Row r)
        {
            count++;bytes+=r.f.size;
            if(r.potential>=0) potential+=r.potential;
            if(r.f.memory<0) unknown++;
            else memory+=r.f.memory;
        }
        internal string Memory=>count!=0 && unknown==count?"—":(unknown>0?"≥ ":"")+Text.Bytes(memory);
    }
}
