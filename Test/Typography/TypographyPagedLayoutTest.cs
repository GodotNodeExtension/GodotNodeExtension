namespace GodotNodeExtension.Tests.Typography;

using System;
using GdUnit4;
using Godot;
using GodotNodeExtension.Component.Typography.Core;
using GodotNodeExtension.Component.Typography.Core.Model;
using static GdUnit4.Assertions;

/// <summary>
/// Page layout starts when a request limits both axes: lines are broken exactly as in a flow, then whole lines
/// are assigned to pages. This suite pins the geometry a consumer needs to select and draw one page.
/// </summary>
[TestSuite]
[RequireGodotRuntime]
public class TypographyPagedLayoutTest
{
    private const float PageWidth = 180f;
    private const float PageHeight = 90f;
    private const float Padding = 6f;

    [TestCase]
    public void BothAxesTurnLinesIntoPages()
    {
        using var engine = new TypographyEngine(new TypographySettings
        {
            LanguageTag = "zh-Hans",
            MaxWidth = PageWidth,
            MaxHeight = PageHeight,
            Padding = Padding,
            LineSpacing = 0f,
            ParagraphSpacing = 0f,
        });

        engine.PrepareAndLayout(Text().AsSpan(), out Vector2 contentSize);

        AssertThat(engine.PageCount).OverrideFailureMessage(
            "a page-sized request with enough text must produce more than one page").IsGreater(1);
        AssertThat(contentSize).IsEqual(new Vector2(PageWidth, PageHeight));

        float available = PageHeight - (Padding * 2f);
        int previousPage = 0;
        int highestPage = 0;

        foreach (LayoutLine line in engine.Lines)
        {
            AssertThat(line.PageIndex >= previousPage).OverrideFailureMessage(
                $"line page indices must not go backwards: {previousPage} -> {line.PageIndex}").IsTrue();
            previousPage = line.PageIndex;
            highestPage = Math.Max(highestPage, line.PageIndex);

            float pageBottom = Padding + ((line.PageIndex + 1) * available);
            if (line.Height <= available)
            {
                AssertThat(line.Y + line.Height <= pageBottom + 0.01f).OverrideFailureMessage(
                    $"line at {line.Y:F2}..{line.Y + line.Height:F2} crosses page {line.PageIndex}'s bottom " +
                    $"{pageBottom:F2}").IsTrue();
            }

            foreach (LayoutElement element in line.Elements)
            {
                AssertThat(element.PageIndex).OverrideFailureMessage(
                    "an element must be on the same page as its line").IsEqual(line.PageIndex);
            }
        }

        AssertThat(engine.PageCount).IsEqual(highestPage + 1);
    }

    [TestCase]
    public void VerticalWritingPaginatesColumnsAcrossPages()
    {
        using var engine = new TypographyEngine(new TypographySettings
        {
            LanguageTag = "zh-Hans",
            WritingMode = WritingMode.VerticalRl,
            MaxWidth = PageWidth,
            MaxHeight = PageHeight,
            Paginate = true,
            Padding = Padding,
            LineSpacing = 0f,
            ParagraphSpacing = 0f,
        });

        engine.PrepareAndLayout(Text().AsSpan(), out Vector2 contentSize);

        AssertThat(engine.PageCount).OverrideFailureMessage(
            "a vertical page request with enough text must produce more than one page").IsGreater(1);
        AssertThat(contentSize).IsEqual(new Vector2(PageWidth, PageHeight));

        float available = PageWidth - (Padding * 2f);
        int previousPage = 0;
        int highestPage = 0;

        foreach (LayoutLine line in engine.Lines)
        {
            AssertThat(line.PageIndex >= previousPage).OverrideFailureMessage(
                $"line page indices must not go backwards: {previousPage} -> {line.PageIndex}").IsTrue();
            previousPage = line.PageIndex;
            highestPage = Math.Max(highestPage, line.PageIndex);

            float pageEdge = Padding + ((line.PageIndex + 1) * available);
            if (line.Height <= available)
            {
                AssertThat(line.Y + line.Height <= pageEdge + 0.01f).OverrideFailureMessage(
                    $"column at {line.Y:F2}..{line.Y + line.Height:F2} crosses page {line.PageIndex}'s edge " +
                    $"{pageEdge:F2}").IsTrue();
            }

            foreach (LayoutElement element in line.Elements)
                AssertThat(element.PageIndex).IsEqual(line.PageIndex);
        }

        AssertThat(engine.PageCount).IsEqual(highestPage + 1);
    }

    [TestCase]
    public void AVerticalFlowWithBothLimitsKeepsOnePage()
    {
        using var engine = new TypographyEngine(new TypographySettings
        {
            LanguageTag = "zh-Hans",
            WritingMode = WritingMode.VerticalRl,
            MaxWidth = PageWidth,
            MaxHeight = PageHeight,
            Padding = Padding,
        });

        engine.PrepareAndLayout(Text().AsSpan(), out _);

        AssertThat(engine.PageCount).OverrideFailureMessage(
            "vertical flow uses both limits for its column length and column width; it is not paginated unless asked")
            .IsEqual(1);
    }

    [TestCase]
    public void PagedLayoutReportsUnresolvedWidowOrphanRequirements()
    {
        using var engine = new TypographyEngine(new TypographySettings
        {
            LanguageTag = "zh-Hans",
            MaxWidth = PageWidth,
            MaxHeight = PageHeight,
            Padding = Padding,
            Requirements = new TypographyRequirements { Orphans = 10, Widows = 10 },
        });

        engine.PrepareAndLayout(Text().AsSpan(), out _);

        AssertThat(engine.PageCount).IsGreater(1);
        AssertThat(engine.LastWarnings.Count).OverrideFailureMessage(
            "a page request with impossible widow/orphan targets must report a warning").IsGreater(0);
        AssertThat(engine.LastWarnings[0].PageIndex is not null).IsTrue();
    }

    [TestCase]
    public void AFlowRequestKeepsOnePage()
    {
        using var engine = new TypographyEngine(new TypographySettings
        {
            LanguageTag = "zh-Hans",
            MaxWidth = PageWidth,
            MaxHeight = 0f,
            Padding = Padding,
        });

        engine.PrepareAndLayout(Text().AsSpan(), out _);

        AssertThat(engine.PageCount).IsEqual(1);
        foreach (LayoutLine line in engine.Lines)
            AssertThat(line.PageIndex).IsEqual(0);
    }

    [TestCase]
    public void ElementsExposeThePageOfTheirLine()
    {
        using var engine = new TypographyEngine(new TypographySettings
        {
            LanguageTag = "zh-Hans",
            MaxWidth = PageWidth,
            MaxHeight = PageHeight,
            Padding = Padding,
        });

        DrawElement[] source = Text();
        engine.PrepareAndLayout(source.AsSpan(), out _);

        LayoutElement[] elements = [.. engine.GetLayoutElements(source)];
        AssertThat(elements.Length).IsGreater(0);

        foreach (LayoutElement element in elements)
        {
            bool found = false;
            foreach (LayoutLine line in engine.Lines)
            {
                foreach (LayoutElement lineElement in line.Elements)
                {
                    if (lineElement.SourceIndex != element.SourceIndex
                        || lineElement.ClusterStart != element.ClusterStart)
                        continue;

                    AssertThat(element.PageIndex).IsEqual(line.PageIndex);
                    found = true;
                    break;
                }

                if (found)
                    break;
            }

            AssertThat(found).OverrideFailureMessage("a flattened element lost its line").IsTrue();
        }
    }

    [TestCase]
    public void TheServerPublishesThePageCount()
    {
        var server = GodotNodeExtension.Component.Typography.Server.TypographyServer.Instance;
        var handle = server.CreateHandle();

        try
        {
            var region = new RegionLayout
            {
                WritingMode = WritingMode.HorizontalTb,
                BlockExtent = PageWidth - (Padding * 2f),
                InlineLimit = PageHeight - (Padding * 2f),
                Expansion = RegionExpansion.Paginate,
            };
            var paragraph = new ParagraphLayout();
            paragraph.Elements.AddRange(Text());
            region.Paragraphs.Add(paragraph);
            var document = new TypographyDocument
            {
                LanguageTag = "zh-Hans",
                Mode = TypographyDocumentMode.Paged,
                Page = new PageStyle
                {
                    Size = new Vector2(PageWidth, PageHeight),
                    Padding = Padding,
                },
            };
            document.Regions.Add(region);

            long requestId = server.RequestDocumentLayout(handle, document);

            for (int attempt = 0; attempt < 600; attempt++)
            {
                while (server.TryGetResult(handle, out var result))
                {
                    if (result.RequestId != requestId)
                        continue;

                    AssertThat(result.PageCount).IsGreater(1);
                    return;
                }

                System.Threading.Thread.Sleep(5);
            }

            AssertThat(false).OverrideFailureMessage("the paged request produced no result").IsTrue();
        }
        finally
        {
            server.ReleaseHandle(handle);
        }
    }

    private static DrawElement[] Text() =>
    [
        new()
        {
            Type = DrawElement.ElementType.Text,
            Text = string.Concat(System.Linq.Enumerable.Repeat(
                "分页只切在整行之间，绝不把一行拆到两页；每一页都有自己的内容盒。", 12)),
            Font = ThemeDB.FallbackFont,
            FontSize = 16,
            Color = new Color(0.1f, 0.1f, 0.1f),
        },
    ];
}
