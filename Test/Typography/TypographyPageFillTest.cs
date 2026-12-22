namespace GodotNodeExtension.Tests.Typography;

using GdUnit4;
using Godot;
using GodotNodeExtension.Component.Typography.Core;
using GodotNodeExtension.Component.Typography.Core.Model;
using static GdUnit4.Assertions;

/// <summary>Page fill stretches inter-line gaps on a page without changing the line boxes themselves.</summary>
[TestSuite]
[RequireGodotRuntime]
public class TypographyPageFillTest
{
    [TestCase]
    public void AllowPageOverfullCanKeepAnOrphanWithItsParagraph()
    {
        TypographyDocumentLayoutResult Layout(bool allowOverfull)
        {
            var document = new TypographyDocument
            {
                LanguageTag = "zh-Hans",
                Page = new PageStyle
                {
                    Size = new Vector2(300f, 70f),
                    Padding = 10f,
                },
            };
            var region = new RegionLayout
            {
                WritingMode = WritingMode.HorizontalTb,
                BlockExtent = 280f,
                InlineLimit = 50f,
                Expansion = RegionExpansion.Paginate,
                Requirements = new TypographyRequirements
                {
                    Orphans = 3,
                    Widows = 0,
                    AllowPageOverfull = allowOverfull,
                },
            };
            var paragraph = new ParagraphLayout();
            paragraph.Elements.Add(new DrawElement
            {
                Type = DrawElement.ElementType.Text,
                Text = string.Concat(System.Linq.Enumerable.Repeat("用于验证孤行控制的文字。", 8)),
                Font = ThemeDB.FallbackFont,
                FontSize = 16,
                Color = new Color(0.1f, 0.1f, 0.1f),
            });
            region.Paragraphs.Add(paragraph);
            document.Regions.Add(region);
            return TypographyDocumentLayout.Layout(document);
        }

        int raggedLines = Layout(allowOverfull: false).Pages[0].Regions[0].Lines.Count;
        int overfullLines = Layout(allowOverfull: true).Pages[0].Regions[0].Lines.Count;

        AssertThat(raggedLines).IsLess(3);
        AssertThat(overfullLines).IsGreaterEqual(3);
    }

    [TestCase]
    public void FlushPageEndsAtTheBodyBottom()
    {
        var document = new TypographyDocument
        {
            LanguageTag = "zh-Hans",
            Page = new PageStyle
            {
                Size = new Vector2(300f, 300f),
                Padding = 10f,
            },
        };

        var region = new RegionLayout
        {
            WritingMode = WritingMode.HorizontalTb,
            BlockExtent = 280f,
            InlineLimit = 280f,
            Expansion = RegionExpansion.Paginate,
            Requirements = new TypographyRequirements
            {
                PageFill = PageFillPolicy.Flush,
                Orphans = 0,
                Widows = 0,
            },
        };
        var paragraph = new ParagraphLayout();
        paragraph.Elements.Add(new DrawElement
        {
            Type = DrawElement.ElementType.Text,
            Text = string.Concat(System.Linq.Enumerable.Repeat("用于验证页面填充的行间距。", 12)),
            Font = ThemeDB.FallbackFont,
            FontSize = 16,
            Color = new Color(0.1f, 0.1f, 0.1f),
        });
        region.Paragraphs.Add(paragraph);
        document.Regions.Add(region);

        TypographyDocumentLayoutResult result = TypographyDocumentLayout.Layout(document);

        TypographyPageLayout page = result.Pages[0];
        var lines = page.Regions[0].Lines;
        AssertThat(lines.Count).IsGreater(1);

        float firstTop = lines[0].Y;
        float lastBottom = lines[lines.Count - 1].Y + lines[lines.Count - 1].Height;
        AssertThat(lastBottom - firstTop).IsEqual(280f);
    }
}
