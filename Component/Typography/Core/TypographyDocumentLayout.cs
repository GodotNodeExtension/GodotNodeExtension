using System;
using System.Collections.Generic;
using System.Text;
using Godot;
using GodotNodeExtension.Component.Typography.Core.Model;
using GodotNodeExtension.Component.Typography.Languages;
using Microsoft.Extensions.Logging;

namespace GodotNodeExtension.Component.Typography.Core;

/// <summary>
/// One output region: a page body or a column slot, with its own writing mode and paragraph layout. A region
/// is never a container of columns; a columned page produces several regions side by side.
/// </summary>
public sealed class TypographyRegionLayout
{
    /// <summary>Document-wide region index this fragment belongs to.</summary>
    public int RegionIndex { get; init; }

    /// <summary>Zero-based column slot inside its page; 0 when the page has no columns.</summary>
    public int ColumnIndex { get; init; }

    /// <summary>Which page band this region belongs to.</summary>
    public RegionKind Kind { get; init; }

    /// <summary>Writing mode used by the region.</summary>
    public WritingMode WritingMode { get; init; }

    /// <summary>Content-space origin of the region's content area.</summary>
    public Vector2 Origin { get; init; }

    /// <summary>Extent the region occupies on this page.</summary>
    public Vector2 Size { get; init; }

    /// <summary>
    /// Block-axis allowance beyond <see cref="Size"/> for an unbreakable line. It is bounded by the page's
    /// padding/gap and leaves <see cref="PageStyle.MinimumGap"/> clear; header/footer bands use 0.
    /// </summary>
    public float Overflow { get; init; }

    /// <summary>
    /// Block-axis coordinate where this page fragment starts in the region's flow coordinates. Renderers subtract
    /// it before applying <see cref="Origin"/>; header/footer bands use 0.
    /// </summary>
    public float FlowOffset { get; init; }

    /// <summary>Lines of this region on this page.</summary>
    public List<LayoutLine> Lines { get; init; } = [];
}

/// <summary>A separator rule drawn by a header or footer band.</summary>
public sealed class TypographyPageRule
{
    /// <summary>Start point of the rule in content space.</summary>
    public Vector2 Start { get; init; }

    /// <summary>End point of the rule in content space.</summary>
    public Vector2 End { get; init; }

    /// <summary>Rule thickness in pixels.</summary>
    public float Thickness { get; init; }

    /// <summary>Rule colour.</summary>
    public Color Color { get; init; }
}

/// <summary>
/// One generated page. Its <see cref="Regions"/> are page-body regions: one region for a single-column page,
/// or one region per column slot for a columned page. A page may also have a header and a footer region, each with
/// its own writing mode; their separator rules are reported separately.
/// </summary>
public sealed class TypographyPageLayout
{
    /// <summary>Zero-based page index.</summary>
    public int Index { get; init; }

    /// <summary>Page size.</summary>
    public Vector2 Size { get; set; }

    /// <summary>Page margin.</summary>
    public float Padding { get; init; }

    /// <summary>Page-body regions, in flow order.</summary>
    public List<TypographyRegionLayout> Regions { get; } = [];

    /// <summary>Header region, or null when the page has no header.</summary>
    public TypographyRegionLayout? Header { get; set; }

    /// <summary>Footer region, or null when the page has no footer.</summary>
    public TypographyRegionLayout? Footer { get; set; }

    /// <summary>Separator rule of the header band, or null.</summary>
    public TypographyPageRule? HeaderRule { get; set; }

    /// <summary>Separator rule of the footer band, or null.</summary>
    public TypographyPageRule? FooterRule { get; set; }

    /// <summary>Logical page number in its section, or null when numbering is suppressed.</summary>
    public int? PageNumber { get; set; }

    /// <summary>Formatted page label in its section, or null when numbering is suppressed.</summary>
    public string? PageLabel { get; set; }

    /// <summary>Title of the document section this page belongs to, when the host supplied one.</summary>
    public string? SectionTitle { get; set; }

    /// <summary>Zero-based index of the document section this page belongs to.</summary>
    public int SectionIndex { get; set; }

    /// <summary>Numbering policy that produced <see cref="PageLabel"/>, or null.</summary>
    public PageNumberingStyle? NumberingStyle { get; set; }
}

/// <summary>One heading resolved to the page that contains its first line; the host builds a TOC from these.</summary>
public sealed class TypographyHeading
{
    /// <summary>Host-supplied stable identifier, or null.</summary>
    public string? Id { get; init; }

    /// <summary>Heading level, 1 = top-level.</summary>
    public int Level { get; init; }

    /// <summary>Heading text.</summary>
    public string? Text { get; init; }

    /// <summary>Zero-based page index containing the heading's first line.</summary>
    public int PageIndex { get; set; }

    /// <summary>Resolved page label of that page, or null when numbering is suppressed.</summary>
    public string? PageLabel { get; set; }

    /// <summary>Zero-based section index containing the heading.</summary>
    public int SectionIndex { get; set; }

    /// <summary>Section title at the heading's page.</summary>
    public string? SectionTitle { get; set; }
}

/// <summary>Result of laying out a <see cref="TypographyDocument"/>.</summary>
public sealed class TypographyDocumentLayoutResult
{
    /// <summary>Page box used for the document; the first page's box when sections differ.</summary>
    public Vector2 ContentSize { get; set; }

    /// <summary>Generated pages, in reading order.</summary>
    public List<TypographyPageLayout> Pages { get; } = [];

    /// <summary>
    /// Flattened elements for a continuous-flow document, or null for a page document. The flat view also includes
    /// elements that are not attached to a line (decorations and fixed-size content).
    /// </summary>
    public List<LayoutElement>? FlowElements { get; set; }

    /// <summary>Soft-rule warnings collected from all regions.</summary>
    public List<TypographyWarning> Warnings { get; } = [];

    /// <summary>Number of pages counted by page-numbering policies.</summary>
    public int CountedPageCount { get; set; }

    /// <summary>Headings and their pages, in document order.</summary>
    public List<TypographyHeading> Headings { get; } = [];
}

/// <summary>
/// Lays out the new Region → Paragraph document. Each region is broken independently with its own writing mode
/// and extents; page/column slots are arrangements of regions, not parents of them. A region's local pages become
/// fragments on consecutive pages in the same column slot.
/// <para>
/// This is the new document path. It deliberately does not mutate the source <see cref="TypographyDocument"/>.
/// Region-local line coordinates start at the region's own content origin; a renderer offsets them by the
/// fragment's <see cref="TypographyRegionLayout.Origin"/>.
/// </para>
/// </summary>
public static class TypographyDocumentLayout
{
    /// <summary>Lay out a document.</summary>
    /// <param name="document">Document model to lay out.</param>
    /// <param name="loggerFactory">Host logger factory, or null for the no-op logger.</param>
    /// <returns>Generated pages, region fragments and warnings.</returns>
    public static TypographyDocumentLayoutResult Layout(
        TypographyDocument document,
        ILoggerFactory? loggerFactory = null)
    {
        ArgumentNullException.ThrowIfNull(document);

        if (document.Mode == TypographyDocumentMode.Flow)
            return LayoutFlow(document, loggerFactory);

        var result = new TypographyDocumentLayoutResult { ContentSize = document.Page.Size };
        List<SectionRun> runs = BuildRuns(document);
        int page = 0;
        int column = 0;
        int nextPageNumber = 1;
        int countedPages = 0;
        int regionIndex = 0;

        for (int runIndex = 0; runIndex < runs.Count; runIndex++)
        {
            SectionRun run = runs[runIndex];
            if (HasContentOnPage(result, page))
            {
                page++;
                column = 0;
            }

            int sectionStartPage = page;

            Vector2 pageSize = run.Page.Size;
            if (pageSize.X <= 0f || pageSize.Y <= 0f)
                throw new ArgumentException("Page size must be positive.", nameof(document));

            int columnCount = Math.Max(1, run.Page.Columns.Count);
            float pagePadding = run.Page.Padding;
            float gap = run.Page.Columns.Gap;
            PageBandStyle? headerStyle = run.Header;
            PageBandStyle? footerStyle = run.Footer;
            float headerExtent = headerStyle?.Extent ?? 0f;
            float footerExtent = footerStyle?.Extent ?? 0f;
            float topMargin = run.Page.Margins?.Top is > 0f ? run.Page.Margins.Top : pagePadding;
            float rightMargin = run.Page.Margins?.Right is > 0f ? run.Page.Margins.Right : pagePadding;
            float bottomMargin = run.Page.Margins?.Bottom is > 0f ? run.Page.Margins.Bottom : pagePadding;
            float leftMargin = run.Page.Margins?.Left is > 0f ? run.Page.Margins.Left : pagePadding;
            float headerGap = headerStyle?.Gap ?? 0f;
            float footerGap = footerStyle?.Gap ?? 0f;
            float availableWidth = pageSize.X - leftMargin - rightMargin - (gap * (columnCount - 1));
            float columnWidth = run.Page.Columns.Width is > 0f
                ? MathF.Min(run.Page.Columns.Width.Value, availableWidth / columnCount)
                : availableWidth / columnCount;
            float bodyTop = topMargin + headerExtent + headerGap;
            float bodyBottom = pageSize.Y - bottomMargin - footerExtent - footerGap;
            float columnHeight = bodyBottom - bodyTop;

            if (columnWidth <= 0f || columnHeight <= 0f)
                throw new ArgumentException(
                    "Page padding, bands and column gaps leave no content area.", nameof(document));

            foreach (RegionLayout region in run.Regions)
            {
                DrawElement[] elements = BuildRegionElements(region);

            if (elements.Length == 0)
                continue;

            if (region.BreakPolicy == RegionBreakPolicy.ForcePage && HasContentOnPage(result, page))
            {
                page++;
                column = 0;
            }
            else if (region.BreakPolicy == RegionBreakPolicy.ForceColumn
                     && HasContentInColumn(result, page, column))
            {
                column++;
                if (column >= columnCount)
                {
                    column = 0;
                    page++;
                }
            }

            bool vertical = region.WritingMode != WritingMode.HorizontalTb;
            bool paginateRegion = document.Mode == TypographyDocumentMode.Paged
                || region.Expansion == RegionExpansion.Paginate;
            float regionSlotWidth = vertical ? availableWidth : columnWidth;
            float blockExtent = region.BlockExtent > 0f
                ? MathF.Min(region.BlockExtent, regionSlotWidth)
                : regionSlotWidth;

            float inlineLimit = region.InlineLimit is > 0f
                ? MathF.Min(region.InlineLimit.Value, columnHeight)
                : paginateRegion
                    ? columnHeight
                    : 0f;

            // TypographySettings.Padding surrounds the content box; MaxWidth/MaxHeight are content extents.
            // Removing the padding here keeps the text inside the region slot instead of letting the line
            // extend one padding past its right/bottom edge.
            float regionPadding = MathF.Max(0f, region.Padding);
            float contentWidth = MathF.Max(1f, blockExtent - (regionPadding * 2f));
            float contentInlineLimit = inlineLimit > 0f
                ? MathF.Max(1f, inlineLimit - (regionPadding * 2f))
                : 0f;

            var settings = new TypographySettings
            {
                LanguageTag = document.LanguageTag,
                WritingMode = region.WritingMode,
                MaxWidth = contentWidth,
                MaxHeight = contentInlineLimit,
                Paginate = false,
                Padding = region.Padding,
                ParagraphSpacing = region.ParagraphSpacing,
                LineSpacing = region.LineSpacing,
                LineHeight = region.LineHeight,
                Baseline = region.Baseline,
                Requirements = region.Requirements ?? document.Requirements,
            };

            using var engine = new TypographyEngine(settings, loggerFactory);
            List<LayoutLine> lines = engine.PrepareAndLayout(elements, out _);

            ResolvedTypography resolved = LanguageProfileRegistry.Shared.Resolve(settings);
            if (paginateRegion)
            {
                // The page builder walks line.Y, which is the block axis in both modes. A horizontal region
                // exhausts the column height; a vertical region exhausts the column width, not its inline length.
                if (vertical)
                    RegionPageBuilder.AssignVerticalPages(lines, contentWidth);
                else
                    RegionPageBuilder.AssignPages(lines, contentInlineLimit, resolved.Requirements);
            }

            int localPageCount = 0;
            foreach (LayoutLine line in lines)
                localPageCount = Math.Max(localPageCount, line.PageIndex + 1);

            if (localPageCount == 0)
                continue;

            int slotPage = page;
            int slotColumn = column;
            bool rightToLeft = run.Page.Progression == PageProgression.RightToLeft;
            float overflowBudget = vertical
                ? MathF.Max(0f, MathF.Min(leftMargin, rightMargin) - run.Page.MinimumGap)
                : MathF.Max(
                    0f,
                    (footerStyle is null ? bottomMargin : footerGap) - run.Page.MinimumGap);

            for (int localPage = 0; localPage < localPageCount; localPage++)
            {
                int targetPage = slotPage;
                int targetColumn = vertical ? 0 : slotColumn;
                TypographyPageLayout target = GetPage(result, targetPage, pageSize, pagePadding);
                target.SectionIndex = runIndex;

                float slotX = vertical
                    ? leftMargin + availableWidth
                    : rightToLeft
                        ? pageSize.X - rightMargin - columnWidth - (targetColumn * (columnWidth + gap))
                        : leftMargin + (targetColumn * (columnWidth + gap));
                Vector2 slotSize = vertical
                    ? new Vector2(availableWidth, columnHeight)
                    : new Vector2(columnWidth, columnHeight);
                Vector2 slotOrigin = new(slotX, bodyTop);

                var fragmentLines = new List<LayoutLine>();
                foreach (LayoutLine line in lines)
                {
                    if (line.PageIndex != localPage)
                        continue;

                    line.PageIndex = targetPage;
                    line.ColumnIndex = targetColumn;
                    line.RegionIndex = regionIndex;

                    for (int i = 0; i < line.Elements.Count; i++)
                    {
                        LayoutElement element = line.Elements[i];
                        element.PageIndex = targetPage;
                        element.ColumnIndex = targetColumn;
                        element.RegionIndex = regionIndex;
                        line.Elements[i] = element;
                    }

                    fragmentLines.Add(line);
                }

                float flowOffset = fragmentLines.Count > 0 ? float.MaxValue : 0f;
                bool verticalFlowFound = false;
                foreach (LayoutLine fragment in fragmentLines)
                {
                    if (vertical)
                    {
                        foreach (LayoutElement element in fragment.Elements)
                        {
                            flowOffset = verticalFlowFound
                                ? MathF.Max(flowOffset, element.Position.X)
                                : element.Position.X;
                            verticalFlowFound = true;
                        }
                    }
                    else
                    {
                        flowOffset = MathF.Min(flowOffset, fragment.Y);
                    }
                }

                if (vertical && !verticalFlowFound)
                    flowOffset = 0f;

                target.Regions.Add(new TypographyRegionLayout
                {
                    RegionIndex = regionIndex,
                    ColumnIndex = targetColumn,
                    WritingMode = region.WritingMode,
                    Origin = slotOrigin,
                    Size = slotSize,
                    Overflow = overflowBudget,
                    FlowOffset = flowOffset,
                    Lines = fragmentLines,
                });

                if (vertical)
                {
                    slotPage++;
                }
                else
                {
                    slotColumn++;
                    if (slotColumn >= columnCount)
                    {
                        slotColumn = 0;
                        slotPage++;
                    }
                }
            }

            page = slotPage;
            column = vertical ? 0 : slotColumn;
            CollectHeadings(result, region, lines, runIndex);
            result.Warnings.AddRange(TypographyLinter.Lint(lines, resolved.Requirements));
            regionIndex++;
            }

            int sectionEndPage = column == 0 ? page - 1 : page;
            ApplyPageLabels(result, run, sectionStartPage, sectionEndPage, ref nextPageNumber, ref countedPages);
        }

        result.CountedPageCount = countedPages;
        ResolveTotalLabels(result);
        ResolveHeadingLabels(result);

        BuildPageFurniture(result, runs, document, loggerFactory);

        if (result.Pages.Count > 0)
            result.ContentSize = result.Pages[0].Size;

        return result;
    }

    private static TypographyDocumentLayoutResult LayoutFlow(
        TypographyDocument document,
        ILoggerFactory? loggerFactory)
    {
        var result = new TypographyDocumentLayoutResult { ContentSize = Vector2.Zero };
        var flowElements = new List<LayoutElement>();
        result.FlowElements = flowElements;
        List<SectionRun> runs = BuildRuns(document);
        FlowDirection growth = document.FlowDirection ?? FlowDirection.Vertical;
        int regionIndex = 0;

        foreach (SectionRun run in runs)
        {
            Vector2 pageSize = run.Page.Size;
            float pagePadding = run.Page.Padding;
            float leftMargin = run.Page.Margins?.Left is > 0f ? run.Page.Margins.Left : pagePadding;
            float rightMargin = run.Page.Margins?.Right is > 0f ? run.Page.Margins.Right : pagePadding;
            float topMargin = run.Page.Margins?.Top is > 0f ? run.Page.Margins.Top : pagePadding;
            float availableWidth = pageSize.X - leftMargin - rightMargin;
            Vector2 cursor = new(leftMargin, topMargin);

            foreach (RegionLayout region in run.Regions)
            {
                DrawElement[] elements = BuildRegionElements(region);
                if (elements.Length == 0)
                    continue;

                bool vertical = region.WritingMode != WritingMode.HorizontalTb;
                bool naturalVerticalGrowth = !vertical;
                bool growsWithDocument = growth == FlowDirection.Vertical
                    ? naturalVerticalGrowth
                    : !naturalVerticalGrowth;
                float blockExtent;
                float inlineLimit;

                if (growsWithDocument)
                {
                    // The document's growth axis is unbounded for this region; the other axis is its
                    // specified cross extent.
                    if (vertical)
                    {
                        blockExtent = region.BlockExtent > 0f
                            ? MathF.Min(region.BlockExtent, availableWidth)
                            : float.MaxValue;
                        inlineLimit = region.InlineLimit is > 0f ? region.InlineLimit.Value : pageSize.Y;
                    }
                    else
                    {
                        blockExtent = region.BlockExtent > 0f
                            ? MathF.Min(region.BlockExtent, availableWidth)
                            : availableWidth;
                        inlineLimit = 0f;
                    }
                }
                else
                {
                    // A differently oriented region is a fixed block in the flow: both extents must be
                    // declared, and it cannot extend without bound on either axis.
                    if (region.BlockExtent <= 0f || region.InlineLimit is not > 0f)
                        throw new ArgumentException(
                            $"A {region.WritingMode} region in a {growth}-growing flow needs a finite "
                            + "BlockExtent and InlineLimit.",
                            nameof(document));

                    blockExtent = MathF.Min(region.BlockExtent, availableWidth);
                    inlineLimit = region.InlineLimit.Value;
                }

                float regionPadding = MathF.Max(0f, region.Padding);
                float contentWidth = MathF.Max(1f, blockExtent - (regionPadding * 2f));

                var settings = new TypographySettings
                {
                    LanguageTag = document.LanguageTag,
                    WritingMode = region.WritingMode,
                    MaxWidth = contentWidth,
                    MaxHeight = inlineLimit > 0f ? MathF.Max(1f, inlineLimit - (regionPadding * 2f)) : 0f,
                    Padding = region.Padding,
                    ParagraphSpacing = region.ParagraphSpacing,
                    LineSpacing = region.LineSpacing,
                    LineHeight = region.LineHeight,
                    Baseline = region.Baseline,
                    Paginate = region.Paginate,
                    Requirements = region.Requirements ?? document.Requirements,
                };

                // The flow request must preserve the caller's request-level geometry; only the page bounds are
                // replaced by the continuous extent.
                TypographySettings flowSettings = settings.Clone();
                flowSettings.Paginate = region.Paginate;

                using var engine = new TypographyEngine(flowSettings, loggerFactory);
                List<LayoutLine> lines = engine.PrepareAndLayout(elements, out Vector2 contentSize);
                if (lines.Count == 0)
                    continue;

                flowElements.AddRange(engine.GetLayoutElements(elements));

                foreach (LayoutLine line in lines)
                {
                    line.PageIndex = 0;
                    line.ColumnIndex = 0;
                    line.RegionIndex = regionIndex;
                }

                float flowOffset = vertical ? 0f : lines[0].Y;
                foreach (LayoutLine line in lines)
                {
                    if (vertical)
                    {
                        foreach (LayoutElement element in line.Elements)
                            flowOffset = MathF.Max(flowOffset, element.Position.X);
                    }
                    else
                    {
                        flowOffset = MathF.Min(flowOffset, line.Y);
                    }
                }

                var page = GetPage(result, 0,
                    new Vector2(MathF.Max(1f, contentSize.X), MathF.Max(1f, contentSize.Y)), 0f);
                page.Regions.Add(new TypographyRegionLayout
                {
                    RegionIndex = regionIndex,
                    WritingMode = region.WritingMode,
                    Origin = cursor,
                    Size = new Vector2(MathF.Max(1f, contentSize.X), MathF.Max(1f, contentSize.Y)),
                    FlowOffset = flowOffset,
                    Lines = lines,
                });

                result.ContentSize = new Vector2(
                    MathF.Max(result.ContentSize.X, cursor.X + contentSize.X),
                    MathF.Max(result.ContentSize.Y, cursor.Y + contentSize.Y));

                if (growth == FlowDirection.Vertical)
                    cursor.Y += contentSize.Y;
                else
                    cursor.X += contentSize.X;

                result.Warnings.AddRange(TypographyLinter.Lint(lines, LanguageProfileRegistry.Shared.Resolve(settings).Requirements));
                regionIndex++;
            }
        }

        if (result.Pages.Count > 0)
        {
            result.Pages[0].Size = result.ContentSize;
            result.CountedPageCount = 1;
        }

        return result;
    }

    private static void CollectHeadings(
        TypographyDocumentLayoutResult result,
        RegionLayout region,
        IReadOnlyList<LayoutLine> lines,
        int sectionIndex)
    {
        for (int paragraphIndex = 0; paragraphIndex < region.Paragraphs.Count; paragraphIndex++)
        {
            ParagraphLayout paragraph = region.Paragraphs[paragraphIndex];
            if (paragraph.HeadingLevel is not > 0)
                continue;

            int pageIndex = -1;
            foreach (LayoutLine line in lines)
            {
                if (line.ParagraphIndex == paragraphIndex)
                {
                    pageIndex = line.PageIndex;
                    break;
                }
            }

            if (pageIndex < 0)
                continue;

            result.Headings.Add(new TypographyHeading
            {
                Id = paragraph.HeadingId,
                Level = paragraph.HeadingLevel.Value,
                Text = paragraph.HeadingText ?? HeadingText(paragraph),
                PageIndex = pageIndex,
                SectionIndex = sectionIndex,
            });
        }
    }

    private static string HeadingText(ParagraphLayout paragraph)
    {
        var builder = new StringBuilder();

        foreach (DrawElement element in paragraph.Elements)
            builder.Append(element.Text);

        return builder.ToString();
    }

    private static void ResolveHeadingLabels(TypographyDocumentLayoutResult result)
    {
        foreach (TypographyHeading heading in result.Headings)
        {
            if (heading.PageIndex < 0 || heading.PageIndex >= result.Pages.Count)
                continue;

            TypographyPageLayout page = result.Pages[heading.PageIndex];
            heading.PageLabel = page.PageLabel;
            heading.SectionIndex = page.SectionIndex;
            heading.SectionTitle = page.SectionTitle;
        }
    }

    private static void ResolveTotalLabels(TypographyDocumentLayoutResult result)
    {
        int total = result.CountedPageCount > 0 ? result.CountedPageCount : result.Pages.Count;

        foreach (TypographyPageLayout page in result.Pages)
        {
            if (page.NumberingStyle is { } style && page.PageNumber is { } number)
                page.PageLabel = PageNumberFormatter.Format(number, style, total);
        }
    }

    private sealed class PageFurnitureCache
    {
        public Dictionary<string, TypographyRegionLayout> Regions { get; } = [];
        public TypographyPageRule? HeaderRule { get; set; }
        public TypographyPageRule? FooterRule { get; set; }
    }

    private static void BuildPageFurniture(
        TypographyDocumentLayoutResult result,
        IReadOnlyList<SectionRun> runs,
        TypographyDocument document,
        ILoggerFactory? loggerFactory)
    {
        int totalPages = result.CountedPageCount > 0 ? result.CountedPageCount : result.Pages.Count;

        for (int runIndex = 0; runIndex < runs.Count; runIndex++)
        {
            SectionRun run = runs[runIndex];
            var cache = new PageFurnitureCache();
            Vector2 pageSize = run.Page.Size;
            float padding = run.Page.Padding;
            float topMargin = run.Page.Margins?.Top is > 0f ? run.Page.Margins.Top : padding;
            float rightMargin = run.Page.Margins?.Right is > 0f ? run.Page.Margins.Right : padding;
            float bottomMargin = run.Page.Margins?.Bottom is > 0f ? run.Page.Margins.Bottom : padding;
            float leftMargin = run.Page.Margins?.Left is > 0f ? run.Page.Margins.Left : padding;
            float headerExtent = run.Header?.Extent ?? 0f;
            float footerExtent = run.Footer?.Extent ?? 0f;
            float contentWidth = pageSize.X - leftMargin - rightMargin;

            foreach (TypographyPageLayout page in result.Pages)
            {
                if (page.SectionIndex != runIndex)
                    continue;

                if (run.Header is { } header)
                {
                    cache.HeaderRule ??= BuildBandRule(
                        header.Separator,
                        leftMargin,
                        topMargin + headerExtent,
                        contentWidth,
                        footer: false);
                    page.HeaderRule = cache.HeaderRule;

                    page.Header = BuildBand(
                        header,
                        RegionKind.Header,
                        new Vector2(leftMargin, topMargin),
                        new Vector2(contentWidth, headerExtent),
                        page,
                        totalPages,
                        document,
                        loggerFactory,
                        cache);
                }

                if (run.Footer is { } footer)
                {
                    float footerTop = pageSize.Y - bottomMargin - footerExtent;
                    cache.FooterRule ??= BuildBandRule(
                        footer.Separator,
                        leftMargin,
                        footerTop,
                        contentWidth,
                        footer: true);
                    page.FooterRule = cache.FooterRule;

                    page.Footer = BuildBand(
                        footer,
                        RegionKind.Footer,
                        new Vector2(leftMargin, footerTop),
                        new Vector2(contentWidth, footerExtent),
                        page,
                        totalPages,
                        document,
                        loggerFactory,
                        cache);
                }

                ApplyPageOverrides(page, run.Furniture);
            }
        }
    }

    private static TypographyPageRule? BuildBandRule(
        PageSeparatorStyle? separator,
        float left,
        float edge,
        float contentWidth,
        bool footer)
    {
        if (separator is not { Enabled: true })
            return null;

        float y = footer ? edge + separator.Offset : edge - separator.Offset;
        return new TypographyPageRule
        {
            Start = new Vector2(left, y),
            End = new Vector2(left + contentWidth, y),
            Thickness = separator.Thickness,
            Color = separator.Color,
        };
    }

    private static TypographyRegionLayout BuildBand(
        PageBandStyle band,
        RegionKind kind,
        Vector2 origin,
        Vector2 size,
        TypographyPageLayout page,
        int totalPages,
        TypographyDocument document,
        ILoggerFactory? loggerFactory,
        PageFurnitureCache cache)
    {
        List<ParagraphLayout> paragraphs = ResolveBandParagraphs(band, page, totalPages);
        string key = BandKey(kind, band, paragraphs);

        if (cache.Regions.TryGetValue(key, out TypographyRegionLayout? shared))
            return shared;

        DrawElement[] elements = BuildElements(paragraphs);
        var settings = new TypographySettings
        {
            LanguageTag = document.LanguageTag,
            WritingMode = band.WritingMode,
            MaxWidth = MathF.Max(1f, size.X - (band.Padding * 2f)),
            MaxHeight = 0f,
            Paginate = false,
            Padding = band.Padding,
            Requirements = document.Requirements,
        };

        using var engine = new TypographyEngine(settings, loggerFactory);
        List<LayoutLine> lines = engine.PrepareAndLayout(elements, out _);

        if (band.Overflow == PageBandOverflow.Clip)
        {
            float blockExtent = band.WritingMode == WritingMode.HorizontalTb ? size.Y : size.X;
            lines.RemoveAll(line => line.Y + line.Height > blockExtent + 0.001f);
        }

        foreach (LayoutLine line in lines)
        {
            line.PageIndex = page.Index;
            line.ColumnIndex = 0;
            line.RegionIndex = -1;

            for (int i = 0; i < line.Elements.Count; i++)
            {
                LayoutElement element = line.Elements[i];
                element.PageIndex = page.Index;
                element.ColumnIndex = 0;
                element.RegionIndex = -1;
                line.Elements[i] = element;
            }
        }

        var region = new TypographyRegionLayout
        {
            RegionIndex = -1,
            ColumnIndex = 0,
            Kind = kind,
            WritingMode = band.WritingMode,
            Origin = origin,
            Size = size,
            Lines = lines,
        };

        cache.Regions[key] = region;
        return region;
    }

    private static List<ParagraphLayout> ResolveBandParagraphs(
        PageBandStyle band,
        TypographyPageLayout page,
        int totalPages)
    {
        var resolved = new List<ParagraphLayout>(band.Paragraphs.Count);

        foreach (ParagraphLayout paragraph in band.Paragraphs)
        {
            var copy = new ParagraphLayout { Settings = paragraph.Settings };

            foreach (DrawElement element in paragraph.Elements)
            {
                DrawElement value = element;

                if (element.PageField is { } field)
                {
                    value.Text = field switch
                    {
                        PageFieldKind.CurrentPage => page.PageLabel ?? page.PageNumber?.ToString(
                            System.Globalization.CultureInfo.InvariantCulture) ?? string.Empty,
                        PageFieldKind.PageCount => totalPages.ToString(
                            System.Globalization.CultureInfo.InvariantCulture),
                        PageFieldKind.SectionTitle => page.SectionTitle ?? string.Empty,
                        PageFieldKind.SubsectionTitle => page.SectionTitle ?? string.Empty,
                        _ => element.Text ?? string.Empty,
                    };
                    value.PageField = null;
                }

                copy.Elements.Add(value);
            }

            resolved.Add(copy);
        }

        return resolved;
    }

    private static string BandKey(RegionKind kind, PageBandStyle band, IReadOnlyList<ParagraphLayout> paragraphs)
    {
        var builder = new StringBuilder();
        builder.Append(kind).Append('|').Append(band.WritingMode).Append('|');

        foreach (ParagraphLayout paragraph in paragraphs)
        {
            foreach (DrawElement element in paragraph.Elements)
            {
                builder.Append(element.Text).Append('\u001f');
            }

            builder.Append('\u001e');
        }

        return builder.ToString();
    }

    private static DrawElement[] BuildRegionElements(RegionLayout region) =>
        BuildElements(region.Paragraphs);

    private static DrawElement[] BuildElements(IReadOnlyList<ParagraphLayout> paragraphs)
    {
        var elements = new List<DrawElement>();

        foreach (ParagraphLayout paragraph in paragraphs)
        {
            if (paragraph.Elements.Count == 0)
                continue;

            if (elements.Count > 0)
            {
                elements.Add(new DrawElement
                {
                    Type = DrawElement.ElementType.Text,
                    IsParagraphBreak = true,
                });
            }

            for (int i = 0; i < paragraph.Elements.Count; i++)
            {
                DrawElement element = paragraph.Elements[i];

                if (i == 0 && paragraph.Settings is not null)
                    element.ParagraphSettings = paragraph.Settings;

                elements.Add(element);
            }
        }

        return [.. elements];
    }

    private static bool HasContentOnPage(TypographyDocumentLayoutResult result, int pageIndex) =>
        pageIndex < result.Pages.Count && result.Pages[pageIndex].Regions.Count > 0;

    private static bool HasContentInColumn(
        TypographyDocumentLayoutResult result,
        int pageIndex,
        int columnIndex)
    {
        if (pageIndex >= result.Pages.Count)
            return false;

        foreach (TypographyRegionLayout region in result.Pages[pageIndex].Regions)
        {
            if (region.ColumnIndex == columnIndex)
                return true;
        }

        return false;
    }

    private sealed class SectionRun
    {
        public required PageStyle Page { get; init; }
        public required IReadOnlyList<RegionLayout> Regions { get; init; }
        public PageNumberingStyle? Numbering { get; init; }
        public PageFurniturePolicy? Furniture { get; init; }
        public string? Title { get; init; }

        public PageBandStyle? Header => Page.Header ?? Furniture?.Header;
        public PageBandStyle? Footer => Page.Footer ?? Furniture?.Footer;
    }

    private static List<SectionRun> BuildRuns(TypographyDocument document)
    {
        var runs = new List<SectionRun>();

        if (document.Sections.Count == 0)
        {
            runs.Add(new SectionRun
            {
                Page = document.Page,
                Regions = document.Regions,
                Numbering = document.Numbering,
                Furniture = document.Furniture,
            });

            return runs;
        }

        foreach (DocumentSection section in document.Sections)
        {
            runs.Add(new SectionRun
            {
                Page = section.Page ?? document.Page,
                Regions = section.Regions,
                Numbering = section.Numbering ?? document.Numbering,
                Furniture = section.Furniture ?? document.Furniture,
                Title = section.Title,
            });
        }

        return runs;
    }

    private static void ApplyPageLabels(
        TypographyDocumentLayoutResult result,
        SectionRun run,
        int firstPage,
        int lastPage,
        ref int nextPageNumber,
        ref int countedPages)
    {
        if (run.Numbering is null || firstPage > lastPage || firstPage >= result.Pages.Count)
            return;

        int end = Math.Min(lastPage, result.Pages.Count - 1);
        int number = run.Numbering.Mode is PageNumberMode.Restart
            or PageNumberMode.LowerRoman
            or PageNumberMode.UpperRoman
            ? run.Numbering.StartNumber
            : nextPageNumber;

        for (int index = firstPage; index <= end; index++)
        {
            TypographyPageLayout page = result.Pages[index];
            page.SectionTitle = run.Title;
            page.NumberingStyle = run.Numbering;

            if (run.Numbering.Mode == PageNumberMode.None)
            {
                page.PageNumber = null;
                page.PageLabel = null;
            }
            else
            {
                page.PageNumber = number;
                page.PageLabel = PageNumberFormatter.Format(number, run.Numbering);
                number++;
            }

            if (run.Numbering.CountInTotal)
                countedPages++;

            ApplyPageOverrides(page, run.Furniture);
        }

        nextPageNumber = number;
    }

    private static void ApplyPageOverrides(TypographyPageLayout page, PageFurniturePolicy? policy)
    {
        if (policy is null)
            return;

        foreach (PageFurnitureOverride exception in policy.Overrides)
        {
            bool matches = exception.PageIndex is { } exact
                ? page.Index == exact
                : page.Index >= exception.FirstPage
                  && (exception.LastPage < 0 || page.Index <= exception.LastPage);

            if (!matches)
                continue;

            if (exception.SuppressHeader)
            {
                page.Header = null;
                page.HeaderRule = null;
            }

            if (exception.SuppressFooter)
            {
                page.Footer = null;
                page.FooterRule = null;
            }

            if (exception.SuppressPageNumber)
            {
                page.PageNumber = null;
                page.PageLabel = null;
            }
        }
    }

    private static TypographyPageLayout GetPage(
        TypographyDocumentLayoutResult result,
        int index,
        Vector2 pageSize,
        float padding)
    {
        while (result.Pages.Count <= index)
        {
            result.Pages.Add(new TypographyPageLayout
            {
                Index = result.Pages.Count,
                Size = pageSize,
                Padding = padding,
            });
        }

        return result.Pages[index];
    }
}
