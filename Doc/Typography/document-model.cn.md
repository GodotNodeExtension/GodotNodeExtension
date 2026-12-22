# 文档模型

Typography 的文档模型是由区域组成、再由页和栏组织的结果。区域是基本单元：它拥有书写模式、范围规则和段落流；
页和栏负责拆分、组织区域，不是区域的父层。

## 层级

```text
TypographyDocument
  RegionLayout
    ParagraphLayout
      DrawElement
```

`PageStyle` 和 `ColumnStyle` 描述页面几何与槽位模板，不是内容容器。页内正文是一个区域；如果正文分成栏，每个
栏槽位就是一个区域。区域内部不再分栏。

`TypographyDocument.Mode` 决定页面范围怎样使用。`Paged` 保持每页有限，并沿行内方向把区域拆到各页，内容不会越过
页面继续延伸；`Flow` 没有页序列、页眉页脚和页码，结果是一张合成页面，`ContentSize` 沿行内方向增长（横排向下增长，
竖排向左增长）。`FlowDirection` 显式声明文档的增长轴。区域仍然保留各自的书写模式：块向与增长轴一致的区域可以在
横向/纵向按该轴增长，但垂直方向的宽/高必须指定；方向不一致的区域是一个有限块，必须同时声明 `BlockExtent` 与
`InlineLimit`。例如，竖向增长的文档中可以有一个横排区域，它的宽度必须有限，并沿竖直方向增长；横向增长文档中的
横排区域则是两个方向都有限的固定块。未声明时默认为 `Vertical`。滚动画布需要连续流而不是页面卡片时使用 `Flow`；
区域、书写模式、段落与需求规则都保持不变。

每一层负责不同的决定：

| 层 | 负责 |
|---|---|
| `TypographyDocument` | 语言、页面模板、文档级需求与有序区域 |
| `PageStyle` | 页宽高、页边距、翻页方向与分栏槽位模板 |
| `ColumnStyle` | 页内正文分成几个区域槽位、宽度/间距/分隔线 |
| `RegionLayout` | 自己的书写模式、范围限制、扩展与断点策略、需求、段落 |
| `ParagraphLayout` | 段落设置与语义元素 |

页是排版生成的，不是内容里写死的。文档描述页面模板以及流过它的区域；分页产生多个竖向排列的区域，分栏产生并排的
区域。

一页除了正文区域，还可以有 `Header` 与 `Footer` 页带。页带也是区域：有自己的书写模式与段落内容，横跨页宽，
不属于正文的栏槽位。页带可带 `PageSeparatorStyle`，在朝向正文的一侧绘制分割线。

栏槽位顺序跟随区域的书写模式：横排区域从左到右填栏，竖排区域从右到左填栏。`PageStyle.Progression.RightToLeft`
也会让横排页面按从右到左的槽位顺序组织。区域的本地页会依次填满当前页的所有栏槽位，再进入下一页。

每个边界都有显式间距：`PageStyle.Margins` 设置四边页边距，未设置的边回退到 `PageStyle.Padding`；`ColumnStyle.Gap`
分隔栏槽位；`PageBandStyle.Padding` 是页眉/页脚内容的内边距，`PageBandStyle.Gap` 是页带与正文之间的间距；
`RegionLayout.Padding` 是正文区域内文字到槽位边缘的内边距。因此页眉位于上页边距加自身内边距处，而不是贴着纸边；
页脚与正文最后一行之间也保留间距。`RegionLayout.ParagraphSpacing` 是每个段落之后的独立间距，不是行距，也不会被
首行缩进替代。传统书籍常用“两字首行缩进、段间不留空”，技术文档或网页式排版则常用显式段间距，因此这个值属于主题
配置，没有一个通用固定数字。`TypographyRequirements.PageFill` 在 `Ragged`（页面在最后一行结束）与 `Flush`（把剩余的块向空间
分配到页面各行之间，使最后一行结束于正文边缘）之间选择。

同一页面模板下的页眉/页脚通常由所有页共享。生成页指向同一个页带区域对象，而不是每页复制一份；只有某一页确实需要
不同内容时才做单页覆盖，这是例外而不是默认。

## 区块

区块是能独立于页选择横排或竖排的单位：

```csharp
var region = new RegionLayout
{
    WritingMode = WritingMode.VerticalRl,
    BlockExtent = 180f,
    InlineLimit = 552f,
    Expansion = RegionExpansion.Paginate,
    BreakPolicy = RegionBreakPolicy.Auto,
};
```

- `BlockExtent` 是垂直于阅读方向的跨度（竖排时即栏宽）。
- `InlineLimit` 是沿阅读方向的跨度；`null` 表示不限。
- `GrowInline` 在流式布局里增长；`Paginate` 使用行内上限，只在整行处切分。
- `Fixed` 保持请求的范围。

段落加入 `region.Paragraphs`；每段有自己的 `ParagraphSettings` 与元素。

## 需求

`TypographyRequirements` 是可配置的软性规则集合：缩进、禁则、中西间距、标点处理、断词、字形替换、对齐、
孤行/寡行目标、页底填充、overfull 策略、注音位置与着重号侧别。

所有字段都是 nullable。`null` 继承语言剖面；显式值覆盖；`0` 或 `false` 关闭规则。解析顺序：

```text
段落 → 文档 → 语言剖面
```

解析结果在 `ResolvedTypography.Requirements` 上，布局与 lint 共用同一份。

## 排版结果

```csharp
TypographyDocumentLayoutResult result = TypographyDocumentLayout.Layout(document);
```

结果包含生成的 `Pages`；每页有 `Regions`，每个区域有自己的行。单栏页只有一个正文区域；分栏页每个栏槽位是一个
区域。跨页区域在同一栏槽位的连续页上产生多个片段。可选的 `Header` / `Footer` 区域及其分割线以页上的
`Header` / `Footer` 与 `HeaderRule` / `FooterRule` 返回。每页还携带解析后的 `SectionTitle`、`PageNumber` 与
格式化后的 `PageLabel`。

行与元素还带有：

- `PageIndex`
- `ColumnIndex`
- `RegionIndex`

消费者可以按页和区域/栏槽位筛选，只绘制其中的片段。行坐标仍在区域的流坐标里；绘制时先减去
`TypographyRegionLayout.FlowOffset` 得到该页片段起点，再加上 `TypographyRegionLayout.Origin` 得到页面位置。

## 服务器请求

```csharp
long requestId = TypographyServer.Instance.RequestDocumentLayout(handle, document);
```

返回的 `LayoutResult` 在 `Document` 中携带文档结果，同时也把扁平的 `Elements` 与 `Lines` 作为同一批行的视图暴露。

## 文档章节

文档可以由宿主定义的有序章节组成。引擎不假设封面、前置页、目录、正文、封底一定存在或按某个顺序出现；章节有
宿主自定义的 `Role` 与 `Metadata`、可选标题，以及自己的区域。

```text
TypographyDocument
  DocumentSection (宿主定义顺序、角色与元数据)
    RegionLayout
      ParagraphLayout
```

章节可以覆盖页面模板、页码策略和页眉页脚策略。带有 `HeadingId` / `HeadingLevel` 的标题段落会在
`TypographyDocumentLayoutResult.Headings` 中返回其首页、页码标签和章节。目录由宿主自己生成；插入目录会改变页序，
因此是宿主侧的两遍操作：先排版、收集标题的页码标签、生成目录、插入后再排版，直到页码映射稳定。

### 与宿主的边界

| 归属 | 负责 |
|---|---|
| 宿主 / 前置系统 | 语义文档结构、章节角色与元数据、标题收集、目录内容、章节标题、哪些页计数、页码序列 |
| 排版引擎 | 有序章节与区域、行排版、分页、页/栏组织、共享页带、页面覆盖、页码标签格式化 |

引擎只透传 `DocumentSection.Role` 与 `Metadata`，不解释它们。封面/目录/正文/封底这类常见预设可以建立在
这些原语之上，但不是核心模型的假设。

## 页眉页脚

页眉/页脚是共享模板，不是每页复制。只要解析结果不变，页就指向同一个页带区域和分割线对象。覆盖分三层：

| 层级 | 示例 |
|---|---|
| 文档 | 默认页眉、页脚、logo 与章节分割线 |
| 章节 | 页眉显示章节标题；页码重新编号 |
| 单页例外 | 某个前置页不显示任何页带；章节起始页不显示页眉 |

每页变化的只是页带的**内容**（当前页码、总页数、章节标题）。页带的布局——书写模式、范围、字号、内边距、
分割线几何——继承自模板，除非某页明确要求布局覆盖。超出页带范围的内容默认裁掉；需要允许页带压到正文上时，把
`PageBandStyle.Overflow` 设为 `Overflow`。

正文中不可拆分的单行如果高于页槽，可以使用少量溢出余量，而不是直接贴到页脚：余量等于相邻 gap 或页边距减去
`PageStyle.MinimumGap`，由 `TypographyRegionLayout.Overflow` 报告；渲染器在这个边界裁切，因此特别大的字号也不会
把 gap 全部吃掉并与页脚相撞。

`DrawElement.PageField` 标记动态文字：`CurrentPage`、`PageCount`、`SectionTitle`、`SubsectionTitle`。宿主还提供
`PageNumberingStyle`，让任意选定的章节不进入计数序列，但仍然占据物理页。`PageNumberFormatter` 把逻辑页码转成该
章节的阿拉伯数字或罗马数字标签；页码序列与哪些章节计数由宿主决定。所有页生成后，格式字符串里的 `{total}` 由
`TypographyDocumentLayoutResult.CountedPageCount` 解析，页带字段按最终标签排版。

## 警告

软性规则在分页之后由 linter 检查。警告进入 `LayoutResult.Warnings`，永远不改几何、不改正文。警告的 `Action`
说明可能需要调整断行、页面策略还是内容本身。日志使用宿主注入的标准 `ILoggerFactory`；引擎没有内置 Godot 日志。


