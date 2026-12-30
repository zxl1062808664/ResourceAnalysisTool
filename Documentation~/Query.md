# 查询速查表

[返回首页](../README.md) · [操作手册](Guide.md) · [版本验证](Validation.md)

将一条表达式粘贴到 **资源浏览** 顶部的搜索框。切换列表和缩略图会沿用当前筛选。要查整个项目，先点「全部」，避免上一次选中的文件夹或子集限制搜索范围。隐藏并保护的目录仍不会出现在列表里。

## 先试这三条

**哪些图片值得优先复核？** 完成深度扫描后，按预估内存从大到小排。同样大的图片按源文件大小排序。

```text
(t:Texture OR t:=Sprite) strict:true sort:-memory,-size
```

**某张图片为什么没出现在结果里？** 先去掉 `strict:true`，只按文件名查找。选中它，在右侧查看引用分类、直接来源和诊断。如果同名，再加目录条件。

```text
name:=Beacon.png path:Assets/Coast/
```

**哪些文件互相引用，却没有有效入口？** 按孤立组聚合候选，再看每组中最大的文件。选中一项后点「查看同一孤立组」，也能看到没有上游的组内文件。

```text
category:=Isolated sort:island,-size
```

## 表达式规则

| 写法 | 行为 | 示例 |
|---|---|---|
| 关键词 | 包含匹配路径、GUID、地址或备注 | `Beacon` |
| `字段:值` | 文本包含匹配，忽略大小写 | `path:"Assets/Old Work"` |
| `:=` 和 `:!=` | 精确匹配或排除 | `ext:=png name:!=Preview.png` |
| `:>`、`:>=`、`:<`、`:<=` | 比较数值或日期 | `size:>2MB modified:<2025-01-01` |
| `:~` | 正则匹配，建议给模式加引号 | `name:~"^Icon_[0-9]+"` |
| `:?` | 指标未知或文本为空 | `native:?` |
| 空格、`AND`、`OR`、`NOT` | 组合条件。先处理 NOT，再处理 AND，最后处理 OR | `(ext:png OR ext:jpg) NOT path:Assets/Legacy/` |
| `sort:` | 逗号分隔优先级，减号降序，默认升序 | `sort:-memory,ref,name` |
| `top:` | 排序后只取前 N 条 | `sort:-size top:50` |

- 多词路径用引号。查询字段名使用英文，`category` 和 `status` 可以使用稳定的英文值。
- 数值按 1024 进位，`1MB` 相当于 1,048,576 字节。未知指标在升降序中都排最后。`native:0` 只找测得为零的项，`native:?` 才会找缺少数据的项。
- 单击列头切换排序方向，按住 Shift 点击其他列添加次级排序。查询里写入的排序条件会在重新筛选时生效。
- 字段的完整名称可在列菜单的方括号或条件面板中查到。常用查询可以通过「保存方案」复用。

## 九个引用筛选

| 目标 | 表达式 | 如何解读 |
|---|---|---|
| 完全无引用 | `strict:true` | 深度扫描范围内无直接、间接来源，也无使用、保护和风险证据 |
| 零直接引用 | `ref:0` | 没有直接来源文件。入口、动态加载项也可能在内 |
| 孤立引用 | `category:=Isolated` | 上游只来自同一孤立候选组 |
| 仅历史引用 | `category:=Historic` | 追溯到历史目录或未启用场景 |
| 仅编辑器引用 | `category:=Editor` | 只找到编辑器侧的使用证据 |
| 仅收集未使用 | `category:=Collected` | 有收集或打包依据，当前没有找到明确调用 |
| 疑似动态引用 | `category:=Possible` | 存在模糊线索、拼接路径或失败记录 |
| 确认有引用 | `category:=Confirmed` | 存在入口、可达依赖、明确的加载目标或运行记录 |
| 无法判断 | `category:=Unknown` | 证据不足、混合或索引待更新 |

每个文件只有一个主分类。`ref:0` 会跨分类查找。若要复现「统计 → 引用分类」中「零直接引用」那一行，用 `category:=Zero`。覆盖不足时 `strict:true` 可能返回空列表，请先看「分析覆盖」。

## 按问题查找

| 想检查什么 | 可复制的查询 |
|---|---|
| 大纹理且开启了 Read/Write | `t:Texture width:>=2048 readable:true sort:-memory` |
| 显存估算最高的 20 张纹理 | `t:Texture gpu:>0 sort:-gpu top:20` |
| 依赖内存占用最高的预制体 | `ext:prefab depsmemory:>0 sort:-depsmemory` |
| 源文件很小、内存放大明显 | `size:<1MB ratio:>10 sort:-ratio` |
| 理论可释放源文件排行 | `potential:>0 sort:-potential` |
| 零直接引用且仍为候选 | `unused:true ref:0 sort:-size` |
| 内容完全相同的文件 | `duplicate:true sort:-waste,name` |
| 有丢失引用或依赖环 | `missing:>0 OR cycle:true` |
| 未完整读取的文件 | `incomplete:true` |
| 有加载或观察记录 | `(loads:>0 OR observed:>0) sort:-loads` |
| 保留项中体积最大的文件 | `keep:true sort:-size top:25` |
| 有打包字节记录的文件 | `packed:>0 sort:-packed top:50` |

**注意**　`memory` 是预估内存，`gpu` 是预估显存，`native` 是编辑器采样，`device` 来自导入的设备记录。它们不能直接相加。清理前请核对动态加载、远程配置和保护规则。
