# Asset Analyzer · Unity 资源分析中心

找出哪些场景和预制体正在使用一张图片，按内存占用排查大资源，或在清理前追溯一组文件的引用来源。支持中文和英文界面，可选接入 YooAsset、HybridCLR 和 Addressables。

**v1.3.0**　[中文操作手册](Documentation~/Guide.md) · [查询速查表](Documentation~/Query.md) · [验证记录](Documentation~/Validation.md) · [更新日志](CHANGELOG.md)

![Unity 资源分析中心的缩略图视图，左侧是目录，右侧显示 Beacon.png 的引用来源和内存数据](Documentation~/images/grid.png)

*Unity 2022.3 实际窗口。演示项目有 45 张原创风景图。选中的 Beacon.png 由两个预制体直接引用，场景通过预制体间接使用它。*

## 安装

在 Unity 的 **Window → Package Manager** 中点击 **+ → Add package from git URL**，粘贴以下地址安装固定版本。使用此方式需要系统能运行 Git。

```text
https://github.com/zxl1062808664/ResourceAnalysisTool.git#v1.3.0
```

也可下载 [UPM 压缩包](https://github.com/zxl1062808664/ResourceAnalysisTool/raw/refs/tags/v1.3.0/Distribution~/com.zxl.asset-analyzer-1.3.0.tgz) 或 [UnityPackage](https://github.com/zxl1062808664/ResourceAnalysisTool/raw/refs/tags/v1.3.0/Distribution~/AssetAnalyzer-1.3.0.unitypackage)。前者用 Package Manager 的 **Add package from tarball** 安装，后者导入到 `Assets/AssetAnalyzer`。三种方式任选一种，避免程序集和 GUID 冲突。[历史安装包](Distribution~/)

包声明的最低版本是 Unity 2021.3。已在 Windows 的 Unity 2022.3.14f1 和 6000.0.29f1 验证。Unity 6 下中文文本排版可能触发字体图集断言，详见[验证记录](Documentation~/Validation.md)。

## 第一次找未使用图片

1. 打开 **Tools → 资源分析中心**，在「设置」核对启用的构建场景、额外入口和可选扩展。
2. 点击右上角的 **深度扫描**。如果总览里显示横线，先到「分析覆盖」查看哪些文件或规则没能完成分析。
3. 在 **总览 → 完全无引用 → 仅看图片** 打开候选列表，默认先显示预估内存最大的图片。
4. 单击一张图，查看右侧的分类原因、引用来源和风险提示。右上角「使用说明」会定位到当前操作的说明。

![按预估内存和源文件大小降序显示的完全无引用图片，右侧给出 Crimson.png 的判定依据](Documentation~/images/strict.png)

> **清理前请复核。** 「完全无引用」只表示本次扫描和已导入记录中没有发现使用证据。远程配置、反射和动态拼接的地址仍可能加载这些文件。扫描不会自动删除资源，隔离会保留备份。

## 从一张图查到场景

在 Project 里右键资源，选择 **Asset Analyzer → Find references**。在引用树中查看上游，或在关系图中切到「我依赖了谁」从场景向下追踪。下图从 `Atlas.unity` 展开到 6 个预制体和 12 张图片，连线汇合的位置能看出哪些图片由多个预制体共用。

![场景、预制体和共享图片组成的依赖关系图](Documentation~/images/graph.png)

## 常用查询

| 要找的文件 | 在「资源浏览」输入 |
|---|---|
| 完全无引用的图片，按内存降序 | `(t:Texture OR t:=Sprite) strict:true sort:-memory,-size` |
| 指定文件是否符合严格条件 | `name:=A.png strict:true` |
| 没有直接来源的文件，包括部分入口 | `ref:0` |
| 彼此引用的孤立资源 | `category:=Isolated sort:island,-size` |
| 含依赖内存最高的 20 个预制体 | `ext:prefab depsmemory:>0 sort:-depsmemory top:20` |
| 内容重复的文件 | `duplicate:true sort:-waste,name` |

在[查询速查表](Documentation~/Query.md)中查看全部九种引用筛选、组合条件、日期、正则和多列排序。

## 更多界面

点击任意截图可查看原图。

| [扫描总览](Documentation~/images/overview.png) | [资源列表与多条件排序](Documentation~/images/browser.png) |
|---|---|
| [![扫描后的资源量、候选与估计体积](Documentation~/images/overview.png)](Documentation~/images/overview.png) | [![按预估内存和引用数排序的图片列表](Documentation~/images/browser.png)](Documentation~/images/browser.png) |
| **九种引用分类** | **按目录查看预估内存** |
| [![按主分类统计文件数](Documentation~/images/classes.png)](Documentation~/images/classes.png) | [![按面积比较不同目录的预估内存](Documentation~/images/memory.png)](Documentation~/images/memory.png) |
| **显示性能** | **离线使用说明** |
| [![均衡模式和缩略图加载预算](Documentation~/images/performance.png)](Documentation~/images/performance.png) | [![内置说明中的完全无引用和零直接引用](Documentation~/images/guide.png)](Documentation~/images/guide.png) |

## 更多工作流

- **内存排查**　对比源文件、预估内存、预估显存、编辑器采样和设备记录。统计多选资源的依赖内存时会去重。显存和内存可能重叠。
- **版本对比**　在「历史报告」保存快照，导入构建与运行记录。可导出 CSV、HTML、TXT 和 JSON。
- **清理与恢复**　标记白名单、分析外部引用、预览重复文件替换，按文件或批次恢复隔离内容。操作前请先保留可回退版本。
- **自定义加载器**　参考[加载规则示例](Samples~/UI-Loader.json)和[操作手册](Documentation~/Guide.md)。[检查清单](Documentation~/Checks.md)包含内存用例与批处理用法。
