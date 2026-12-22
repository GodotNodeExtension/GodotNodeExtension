namespace GodotNodeExtension.Tests.Typography;

using GdUnit4;
using Godot;
using GodotNodeExtension.Component.Typography.Core;
using GodotNodeExtension.Component.Typography.Core.Model;
using GodotNodeExtension.Component.Typography.Server;
using static GdUnit4.Assertions;

/// <summary>
/// Pins the shape of the new document tree: page → columns → flow region → paragraphs. The engine is migrated
/// onto this model separately, so these cases are deliberately independent of line breaking.
/// </summary>
[TestSuite]
[RequireGodotRuntime]
public class TypographyDocumentModelTest
{
    [TestCase]
    public void ADocumentDescribesPageColumnsRegionsAndParagraphs()
    {
        var document = new TypographyDocument
        {
            LanguageTag = "zh-Hans",
            Page = new PageStyle
            {
                Size = new Vector2(420f, 600f),
                Padding = 24f,
                Columns = new ColumnStyle { Count = 2, Gap = 18f },
            },
            Requirements = new TypographyRequirements { FirstLineIndent = 2 },
        };

        var region = new RegionLayout
        {
            WritingMode = WritingMode.VerticalRl,
            BlockExtent = 180f,
            InlineLimit = 552f,
            Expansion = RegionExpansion.Paginate,
        };

        region.Paragraphs.Add(new ParagraphLayout
        {
            Settings = new ParagraphSettings { FirstLineIndent = 0 },
        });
        document.Regions.Add(region);

        AssertThat(document.Page.Size).IsEqual(new Vector2(420f, 600f));
        AssertThat(document.Page.Columns.Count).IsEqual(2);
        AssertThat(document.Regions.Count).IsEqual(1);
        AssertThat(document.Regions[0].WritingMode).IsEqual(WritingMode.VerticalRl);
        AssertThat(document.Regions[0].Paragraphs.Count).IsEqual(1);
    }

    [TestCase]
    public void APageCanCarryHeaderAndFooterBandsWithSeparatorRules()
    {
        var page = new PageStyle
        {
            Size = new Vector2(320f, 480f),
            Padding = 20f,
            Header = new PageBandStyle
            {
                Extent = 28f,
                Separator = new PageSeparatorStyle
                {
                    Enabled = true,
                    Thickness = 2f,
                    Offset = 4f,
                },
            },
            Footer = new PageBandStyle
            {
                Extent = 24f,
                Separator = new PageSeparatorStyle { Enabled = true },
            },
        };

        AssertThat(page.Header).IsNotNull();
        AssertThat(page.Footer).IsNotNull();
        AssertThat(page.Header!.Extent).IsEqual(28f);
        AssertThat(page.Header.Separator is { Enabled: true, Thickness: 2f }).IsTrue();
        AssertThat(page.Footer!.Separator is { Enabled: true }).IsTrue();
    }

    [TestCase]
    public void PageMarginsBandGapAndPaddingAreIndependent()
    {
        var document = new TypographyDocument
        {
            LanguageTag = "zh-Hans",
            Page = new PageStyle
            {
                Size = new Vector2(400f, 400f),
                Padding = 8f,
                MinimumGap = 4f,
                Margins = new PageMargins { Top = 30f, Right = 20f, Bottom = 30f, Left = 20f },
                Header = new PageBandStyle { Extent = 20f, Padding = 5f, Gap = 10f },
                Footer = new PageBandStyle { Extent = 16f, Padding = 4f, Gap = 8f },
            },
        };

        var region = new RegionLayout { BlockExtent = 300f, InlineLimit = 300f };
        var paragraph = new ParagraphLayout();
        paragraph.Elements.Add(new DrawElement
        {
            Type = DrawElement.ElementType.Text,
            Text = "正文",
            Font = ThemeDB.FallbackFont,
            FontSize = 16,
            Color = new Color(0.1f, 0.1f, 0.1f),
        });
        region.Paragraphs.Add(paragraph);
        document.Regions.Add(region);

        TypographyDocumentLayoutResult result = TypographyDocumentLayout.Layout(document);
        TypographyPageLayout page = result.Pages[0];

        AssertThat(page.Header!.Origin).IsEqual(new Vector2(20f, 30f));
        AssertThat(page.Header.Size.X).IsEqual(360f);
        AssertThat(page.Regions[0].Origin).IsEqual(new Vector2(20f, 60f));
        AssertThat(page.Regions[0].Overflow).IsEqual(4f);
        AssertThat(page.Footer!.Origin.Y).IsEqual(354f);
    }

    [TestCase]
    public void HeaderAndFooterBandsAreRegionsWithSeparatorRules()
    {
        var document = new TypographyDocument
        {
            LanguageTag = "zh-Hans",
            Page = new PageStyle
            {
                Size = new Vector2(300f, 400f),
                Padding = 10f,
                Header = new PageBandStyle
                {
                    Extent = 30f,
                    Separator = new PageSeparatorStyle { Enabled = true, Offset = 2f },
                },
                Footer = new PageBandStyle
                {
                    Extent = 20f,
                    Separator = new PageSeparatorStyle { Enabled = true },
                },
            },
        };

        var region = new RegionLayout { BlockExtent = 280f, InlineLimit = 330f };
        var paragraph = new ParagraphLayout();
        paragraph.Elements.Add(new DrawElement
        {
            Type = DrawElement.ElementType.Text,
            Text = "正文",
            Font = ThemeDB.FallbackFont,
            FontSize = 16,
            Color = new Color(0.1f, 0.1f, 0.1f),
        });
        region.Paragraphs.Add(paragraph);
        document.Regions.Add(region);

        var secondRegion = new RegionLayout
        {
            BlockExtent = 280f,
            InlineLimit = 330f,
            BreakPolicy = RegionBreakPolicy.ForcePage,
        };
        var secondParagraph = new ParagraphLayout();
        secondParagraph.Elements.Add(new DrawElement
        {
            Type = DrawElement.ElementType.Text,
            Text = "第二页正文",
            Font = ThemeDB.FallbackFont,
            FontSize = 16,
            Color = new Color(0.1f, 0.1f, 0.1f),
        });
        secondRegion.Paragraphs.Add(secondParagraph);
        document.Regions.Add(secondRegion);

        TypographyDocumentLayoutResult result = TypographyDocumentLayout.Layout(document);

        TypographyPageLayout page = result.Pages[0];
        AssertThat(page.Header is { Kind: RegionKind.Header }).IsTrue();
        AssertThat(page.Footer is { Kind: RegionKind.Footer }).IsTrue();
        AssertThat(page.HeaderRule).IsNotNull();
        AssertThat(page.FooterRule).IsNotNull();
        AssertThat(page.Regions[0].Origin.Y).IsEqual(40f);
        AssertThat(result.Pages.Count).IsEqual(2);
        AssertThat(ReferenceEquals(page.Header, result.Pages[1].Header)).IsTrue();
        AssertThat(ReferenceEquals(page.FooterRule, result.Pages[1].FooterRule)).IsTrue();
    }

    [TestCase]
    public void DocumentSectionsCarryPagePolicyAndFurnitureFields()
    {
        var section = new DocumentSection
        {
            Role = "chapter",
            Metadata = new System.Collections.Generic.Dictionary<string, string> { ["level"] = "1" },
            Title = "第一章",
            Numbering = new PageNumberingStyle
            {
                Mode = PageNumberMode.Restart,
                StartNumber = 1,
                CountInTotal = true,
            },
            Furniture = new PageFurniturePolicy
            {
                Header = new PageBandStyle
                {
                    Extent = 24f,
                    Separator = new PageSeparatorStyle { Enabled = true },
                },
            },
        };

        var pageNumber = new DrawElement
        {
            Type = DrawElement.ElementType.Text,
            Text = "页码",
            PageField = PageFieldKind.CurrentPage,
        };
        section.Furniture.Header!.Paragraphs.Add(new ParagraphLayout());
        section.Furniture.Header.Paragraphs[0].Elements.Add(pageNumber);

        AssertThat(section.Role).IsEqual("chapter");
        AssertThat(section.Metadata["level"]).IsEqual("1");
        AssertThat(section.Numbering!.Mode).IsEqual(PageNumberMode.Restart);
        AssertThat(section.Furniture.Header.Paragraphs[0].Elements[0].PageField)
            .IsEqual(PageFieldKind.CurrentPage);
    }

    [TestCase]
    public void SectionsProducePagesWithTheirOwnLabels()
    {
        var document = new TypographyDocument
        {
            LanguageTag = "zh-Hans",
            Page = new PageStyle { Size = new Vector2(300f, 400f), Padding = 10f },
        };

        var cover = new DocumentSection
        {
            Role = "cover",
            Numbering = new PageNumberingStyle { Mode = PageNumberMode.None, CountInTotal = false },
            Title = "封面",
        };
        cover.Regions.Add(TextRegion("封面"));
        document.Sections.Add(cover);

        var body = new DocumentSection
        {
            Role = "body",
            Numbering = new PageNumberingStyle
            {
                Mode = PageNumberMode.Restart,
                StartNumber = 1,
                Format = "第 {n}/{total} 页",
            },
            Title = "正文",
        };
        body.Regions.Add(TextRegion("正文第一页"));
        document.Sections.Add(body);

        TypographyDocumentLayoutResult result = TypographyDocumentLayout.Layout(document);

        AssertThat(result.Pages.Count).IsEqual(2);
        AssertThat(result.Pages[0].PageLabel).IsNull();
        AssertThat(result.Pages[0].SectionTitle).IsEqual("封面");
        AssertThat(result.Pages[1].PageLabel).IsEqual("第 1/1 页");
        AssertThat(result.Pages[1].PageNumber).IsEqual(1);
        AssertThat(result.Pages[1].SectionTitle).IsEqual("正文");
    }

    [TestCase]
    public void HeadingsResolveToTheirFirstPage()
    {
        var document = new TypographyDocument
        {
            LanguageTag = "zh-Hans",
            Numbering = new PageNumberingStyle { Mode = PageNumberMode.Restart },
            Page = new PageStyle { Size = new Vector2(300f, 400f), Padding = 10f },
        };

        var region = new RegionLayout { BlockExtent = 280f, InlineLimit = 380f };
        var heading = new ParagraphLayout
        {
            HeadingId = "h1",
            HeadingLevel = 1,
            HeadingText = "第一章",
        };
        heading.Elements.Add(new DrawElement
        {
            Type = DrawElement.ElementType.Text,
            Text = "第一章",
            Font = ThemeDB.FallbackFont,
            FontSize = 20,
            Color = new Color(0.1f, 0.1f, 0.1f),
        });
        region.Paragraphs.Add(heading);
        document.Regions.Add(region);

        TypographyDocumentLayoutResult result = TypographyDocumentLayout.Layout(document);

        AssertThat(result.Headings.Count).IsEqual(1);
        AssertThat(result.Headings[0].Id).IsEqual("h1");
        AssertThat(result.Headings[0].PageIndex).IsEqual(0);
        AssertThat(result.Headings[0].PageLabel).IsEqual("1");
    }

    private static RegionLayout TextRegion(string text, bool forcePage = false)
    {
        var region = new RegionLayout
        {
            BlockExtent = 280f,
            InlineLimit = 380f,
            BreakPolicy = forcePage ? RegionBreakPolicy.ForcePage : RegionBreakPolicy.Auto,
        };
        var paragraph = new ParagraphLayout();
        paragraph.Elements.Add(new DrawElement
        {
            Type = DrawElement.ElementType.Text,
            Text = text,
            Font = ThemeDB.FallbackFont,
            FontSize = 16,
            Color = new Color(0.1f, 0.1f, 0.1f),
        });
        region.Paragraphs.Add(paragraph);
        return region;
    }

    [TestCase]
    public void PageFieldsResolveInsideSharedHeaderTemplates()
    {
        var header = new PageBandStyle
        {
            Extent = 28f,
            Paragraphs =
            {
                new ParagraphLayout(),
            },
        };
        header.Paragraphs[0].Elements.Add(new DrawElement
        {
            Type = DrawElement.ElementType.Text,
            Text = "第 ",
            Font = ThemeDB.FallbackFont,
            FontSize = 12,
        });
        header.Paragraphs[0].Elements.Add(new DrawElement
        {
            Type = DrawElement.ElementType.Text,
            Text = "页码",
            PageField = PageFieldKind.CurrentPage,
            Font = ThemeDB.FallbackFont,
            FontSize = 12,
        });
        header.Paragraphs[0].Elements.Add(new DrawElement
        {
            Type = DrawElement.ElementType.Text,
            Text = " 页",
            Font = ThemeDB.FallbackFont,
            FontSize = 12,
        });

        var document = new TypographyDocument
        {
            LanguageTag = "zh-Hans",
            Numbering = new PageNumberingStyle { Mode = PageNumberMode.Restart },
            Page = new PageStyle
            {
                Size = new Vector2(300f, 400f),
                Padding = 10f,
                Header = header,
            },
        };
        document.Regions.Add(TextRegion("第一页"));
        document.Regions.Add(TextRegion("第二页", forcePage: true));

        TypographyDocumentLayoutResult result = TypographyDocumentLayout.Layout(document);

        AssertThat(result.Pages.Count).IsEqual(2);
        AssertThat(HeaderText(result.Pages[0].Header)).IsEqual("第 1 页");
        AssertThat(HeaderText(result.Pages[1].Header)).IsEqual("第 2 页");
        AssertThat(ReferenceEquals(result.Pages[0].Header, result.Pages[1].Header)).IsFalse();
    }

    private static string HeaderText(TypographyRegionLayout? region)
    {
        if (region is null)
            return string.Empty;

        var text = new System.Text.StringBuilder();
        foreach (LayoutLine line in region.Lines)
        {
            foreach (LayoutElement element in line.Elements)
                text.Append(element.Text);
        }

        return text.ToString();
    }

    [TestCase]
    public void PageBandContentIsClippedToItsExtent()
    {
        static PageStyle PageWith(PageBandOverflow overflow)
        {
            var band = new PageBandStyle
            {
                Extent = 8f,
                Overflow = overflow,
            };
            band.Paragraphs.Add(new ParagraphLayout());
            band.Paragraphs[0].Elements.Add(new DrawElement
            {
                Type = DrawElement.ElementType.Text,
                Text = "这一行页眉比页带高",
                Font = ThemeDB.FallbackFont,
                FontSize = 16,
            });

            return new PageStyle
            {
                Size = new Vector2(300f, 400f),
                Padding = 10f,
                Header = band,
            };
        }

        var clipped = new TypographyDocument { LanguageTag = "zh-Hans", Page = PageWith(PageBandOverflow.Clip) };
        clipped.Regions.Add(TextRegion("正文"));
        var overflowing = new TypographyDocument
        {
            LanguageTag = "zh-Hans",
            Page = PageWith(PageBandOverflow.Overflow),
        };
        overflowing.Regions.Add(TextRegion("正文"));

        TypographyDocumentLayoutResult clippedResult = TypographyDocumentLayout.Layout(clipped);
        TypographyDocumentLayoutResult overflowResult = TypographyDocumentLayout.Layout(overflowing);

        AssertThat(clippedResult.Pages[0].Header!.Lines.Count).IsEqual(0);
        AssertThat(overflowResult.Pages[0].Header!.Lines.Count).IsGreater(0);
    }

    [TestCase]
    public void PageLabelsFollowTheSectionMode()
    {
        var roman = new PageNumberingStyle { Mode = PageNumberMode.LowerRoman };
        var upper = new PageNumberingStyle { Mode = PageNumberMode.UpperRoman };
        var formatted = new PageNumberingStyle
        {
            Mode = PageNumberMode.Restart,
            Format = "第 {n} 页 / 共 {total} 页",
        };

        AssertThat(PageNumberFormatter.Format(4, roman)).IsEqual("iv");
        AssertThat(PageNumberFormatter.Format(4, upper)).IsEqual("IV");
        AssertThat(PageNumberFormatter.Format(1, new PageNumberingStyle { Mode = PageNumberMode.None })).IsNull();
        AssertThat(PageNumberFormatter.Format(3, formatted, 12)).IsEqual("第 3 页 / 共 12 页");
    }

    [TestCase]
    public void ARegionDefaultsToGrowingInline()
    {
        var region = new RegionLayout();

        AssertThat(region.Expansion).IsEqual(RegionExpansion.GrowInline);
        AssertThat(region.BreakPolicy).IsEqual(RegionBreakPolicy.Auto);
        AssertThat(region.WritingMode).IsEqual(WritingMode.HorizontalTb);
    }

    [TestCase]
    public void TheServerPublishesTheDocumentResult()
    {
        var document = new TypographyDocument
        {
            LanguageTag = "zh-Hans",
            Page = new PageStyle
            {
                Size = new Vector2(320f, 220f),
                Padding = 12f,
            },
        };

        var region = new RegionLayout { BlockExtent = 296f, InlineLimit = 196f, Expansion = RegionExpansion.Paginate };
        var paragraph = new ParagraphLayout();
        paragraph.Elements.Add(new DrawElement
        {
            Type = DrawElement.ElementType.Text,
            Text = "文档模型通过服务器返回分页结果。",
            Font = ThemeDB.FallbackFont,
            FontSize = 16,
            Color = new Color(0.1f, 0.1f, 0.1f),
        });
        region.Paragraphs.Add(paragraph);
        document.Regions.Add(region);

        var server = TypographyServer.Instance;
        var handle = server.CreateHandle();

        try
        {
            long requestId = server.RequestDocumentLayout(handle, document);
            AssertThat(requestId).IsGreater(0);

            LayoutResult? result = null;
            for (int attempt = 0; attempt < 600 && result is null; attempt++)
            {
                while (server.TryGetResult(handle, out LayoutResult candidate))
                {
                    if (candidate.RequestId == requestId)
                    {
                        result = candidate;
                        break;
                    }
                }

                if (result is null)
                    OS.DelayMsec(5);
            }

            AssertThat(result).IsNotNull();
            AssertThat(result!.Document).IsNotNull();
            AssertThat(result.PageCount).IsGreater(0);
            AssertThat(result.Lines is { Count: > 0 }).IsTrue();
        }
        finally
        {
            server.ReleaseHandle(handle);
        }
    }

    [TestCase]
    public void RegionBreakPolicyForcesAColumnOrPage()
    {
        var document = new TypographyDocument
        {
            LanguageTag = "zh-Hans",
            Page = new PageStyle
            {
                Size = new Vector2(360f, 240f),
                Padding = 16f,
                Columns = new ColumnStyle { Count = 2, Gap = 12f },
            },
        };

        for (int i = 0; i < 3; i++)
        {
            var region = new RegionLayout
            {
                BlockExtent = 156f,
                InlineLimit = 208f,
                Expansion = RegionExpansion.Paginate,
                BreakPolicy = i switch
                {
                    1 => RegionBreakPolicy.ForceColumn,
                    2 => RegionBreakPolicy.ForcePage,
                    _ => RegionBreakPolicy.Auto,
                },
            };

            var paragraph = new ParagraphLayout();
            paragraph.Elements.Add(new DrawElement
            {
                Type = DrawElement.ElementType.Text,
                Text = $"区块 {i + 1}",
                Font = ThemeDB.FallbackFont,
                FontSize = 16,
                Color = new Color(0.1f, 0.1f, 0.1f),
            });
            region.Paragraphs.Add(paragraph);
            document.Regions.Add(region);
        }

        TypographyDocumentLayoutResult result = TypographyDocumentLayout.Layout(document);

        AssertThat(result.Pages[0].Regions.Count).IsEqual(2);
        AssertThat(result.Pages[0].Regions[0].ColumnIndex).IsEqual(0);
        AssertThat(result.Pages[0].Regions[0].RegionIndex).IsEqual(0);
        AssertThat(result.Pages[0].Regions[1].ColumnIndex).IsEqual(1);
        AssertThat(result.Pages[0].Regions[1].RegionIndex).IsEqual(1);
        AssertThat(result.Pages[1].Regions[0].RegionIndex).IsEqual(2);
    }

    [TestCase]
    public void AFlowRegionFillsCurrentPageColumnsBeforeAdvancing()
    {
        var document = new TypographyDocument
        {
            LanguageTag = "zh-Hans",
            Page = new PageStyle
            {
                Size = new Vector2(400f, 300f),
                Padding = 20f,
                Columns = new ColumnStyle { Count = 2, Gap = 20f },
            },
        };

        var region = new RegionLayout
        {
            BlockExtent = 170f,
            InlineLimit = 200f,
            Expansion = RegionExpansion.Paginate,
        };
        var paragraph = new ParagraphLayout();
        paragraph.Elements.Add(new DrawElement
        {
            Type = DrawElement.ElementType.Text,
            Text = string.Concat(System.Linq.Enumerable.Repeat("分栏填充测试。", 80)),
            Font = ThemeDB.FallbackFont,
            FontSize = 16,
            Color = new Color(0.1f, 0.1f, 0.1f),
        });
        region.Paragraphs.Add(paragraph);
        document.Regions.Add(region);

        TypographyDocumentLayoutResult result = TypographyDocumentLayout.Layout(document);

        AssertThat(result.Pages.Count).IsGreater(1);
        AssertThat(result.Pages[0].Regions.Count).IsEqual(2);
        AssertThat(result.Pages[0].Regions[0].ColumnIndex).IsEqual(0);
        AssertThat(result.Pages[0].Regions[1].ColumnIndex).IsEqual(1);
        AssertThat(result.Pages[0].Regions[0].Lines.Count).IsGreater(0);
        AssertThat(result.Pages[0].Regions[1].Lines.Count).IsGreater(0);
        AssertThat(result.Pages[0].Regions[0].Origin.X).IsEqual(20f);
        AssertThat(result.Pages[0].Regions[1].Origin.X).IsEqual(210f);

        foreach (TypographyPageLayout page in result.Pages)
        {
            foreach (TypographyRegionLayout column in page.Regions)
            {
                foreach (LayoutLine line in column.Lines)
                {
                    AssertThat(line.Y + line.Height - column.FlowOffset)
                        .OverrideFailureMessage(
                            $"page {page.Index} column {column.ColumnIndex}: line overflows its page slot")
                        .IsLessEqual(column.Size.Y + 0.01f);
                }
            }
        }
    }

    [TestCase]
    public void VerticalRegionsUseThePageBodyWidth()
    {
        var document = new TypographyDocument
        {
            LanguageTag = "zh-Hans",
            Page = new PageStyle
            {
                Size = new Vector2(400f, 400f),
                Padding = 20f,
                Columns = new ColumnStyle { Count = 2, Gap = 20f },
            },
        };

        for (int i = 0; i < 2; i++)
        {
            var region = new RegionLayout
            {
                WritingMode = WritingMode.VerticalRl,
                BlockExtent = 170f,
                InlineLimit = 320f,
            };
            var paragraph = new ParagraphLayout();
            paragraph.Elements.Add(new DrawElement
            {
                Type = DrawElement.ElementType.Text,
                Text = $"直排第{i + 1}栏",
                Font = ThemeDB.FallbackFont,
                FontSize = 16,
                Color = new Color(0.1f, 0.1f, 0.1f),
            });
            region.Paragraphs.Add(paragraph);
            document.Regions.Add(region);
        }

        TypographyDocumentLayoutResult result = TypographyDocumentLayout.Layout(document);

        TypographyPageLayout page = result.Pages[0];
        AssertThat(page.Regions.Count).IsEqual(1);
        AssertThat(page.Regions[0].ColumnIndex).IsEqual(0);
        AssertThat(page.Regions[0].Origin.X).IsEqual(360f);
        AssertThat(page.Regions[0].Size.X).IsEqual(340f);
    }

    [TestCase]
    public void AVerticalRegionPaginatesByItsBlockExtent()
    {
        var document = new TypographyDocument
        {
            LanguageTag = "zh-Hans",
            Page = new PageStyle
            {
                Size = new Vector2(160f, 320f),
                Padding = 10f,
            },
        };

        var region = new RegionLayout
        {
            WritingMode = WritingMode.VerticalRl,
            BlockExtent = 140f,
            InlineLimit = 300f,
            Expansion = RegionExpansion.Paginate,
        };

        var paragraph = new ParagraphLayout();
        paragraph.Elements.Add(new DrawElement
        {
            Type = DrawElement.ElementType.Text,
            Text = string.Concat(System.Linq.Enumerable.Repeat("竖排内容用于验证区块宽度分页。", 12)),
            Font = ThemeDB.FallbackFont,
            FontSize = 16,
            Color = new Color(0.1f, 0.1f, 0.1f),
        });
        region.Paragraphs.Add(paragraph);
        document.Regions.Add(region);

        TypographyDocumentLayoutResult result = TypographyDocumentLayout.Layout(document);

        AssertThat(result.Pages.Count).IsGreater(1);
        AssertThat(result.Pages[0].Regions[0].WritingMode).IsEqual(WritingMode.VerticalRl);
        AssertThat(result.Pages[0].Regions[0].Origin.X).IsEqual(150f);
        AssertThat(result.Pages[0].Regions[0].Size.X).IsEqual(140f);
        AssertThat(result.Pages[0].Regions[0].Lines.Count).IsGreater(0);
    }

    [TestCase]
    public void PagedDocumentKeepsGrowInlineRegionsInsideFinitePages()
    {
        var document = new TypographyDocument
        {
            LanguageTag = "zh-Hans",
            Mode = TypographyDocumentMode.Paged,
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
            Expansion = RegionExpansion.GrowInline,
        };
        var paragraph = new ParagraphLayout();
        paragraph.Elements.Add(new DrawElement
        {
            Type = DrawElement.ElementType.Text,
            Text = string.Concat(System.Linq.Enumerable.Repeat("分页模式不允许区域向行内方向无限延伸。", 12)),
            Font = ThemeDB.FallbackFont,
            FontSize = 16,
            Color = new Color(0.1f, 0.1f, 0.1f),
        });
        region.Paragraphs.Add(paragraph);
        document.Regions.Add(region);

        TypographyDocumentLayoutResult result = TypographyDocumentLayout.Layout(document);

        AssertThat(result.Pages.Count).IsGreater(1);
        AssertThat(result.ContentSize).IsEqual(new Vector2(300f, 70f));
    }

    [TestCase]
    public void FlowDirectionAllowsMixedRegionWritingModes()
    {
        var document = new TypographyDocument
        {
            LanguageTag = "zh-Hans",
            Mode = TypographyDocumentMode.Flow,
            FlowDirection = FlowDirection.Vertical,
            Page = new PageStyle { Size = new Vector2(300f, 1f) },
        };
        var region = new RegionLayout { WritingMode = WritingMode.HorizontalTb, BlockExtent = 280f };
        var paragraph = new ParagraphLayout();
        paragraph.Elements.Add(new DrawElement
        {
            Type = DrawElement.ElementType.Text,
            Text = "竖直流式文档里也可以有横排区域。",
            Font = ThemeDB.FallbackFont,
            FontSize = 16,
            Color = new Color(0.1f, 0.1f, 0.1f),
        });
        region.Paragraphs.Add(paragraph);
        document.Regions.Add(region);

        TypographyDocumentLayoutResult result = TypographyDocumentLayout.Layout(document);

        AssertThat(result.Pages.Count).IsEqual(1);
        AssertThat(result.Pages[0].Regions[0].Lines.Count).IsGreater(0);
    }

    [TestCase]
    public void HorizontalFlowCanContainAFixedHorizontalRegion()
    {
        var document = new TypographyDocument
        {
            LanguageTag = "zh-Hans",
            Mode = TypographyDocumentMode.Flow,
            FlowDirection = FlowDirection.Horizontal,
            Page = new PageStyle { Size = new Vector2(300f, 60f) },
        };
        var region = new RegionLayout
        {
            WritingMode = WritingMode.HorizontalTb,
            BlockExtent = 280f,
            InlineLimit = 60f,
        };
        var paragraph = new ParagraphLayout();
        paragraph.Elements.Add(new DrawElement
        {
            Type = DrawElement.ElementType.Text,
            Text = "横向流动文档中的横排区域需要两个方向都有限。",
            Font = ThemeDB.FallbackFont,
            FontSize = 16,
            Color = new Color(0.1f, 0.1f, 0.1f),
        });
        region.Paragraphs.Add(paragraph);
        document.Regions.Add(region);

        TypographyDocumentLayoutResult result = TypographyDocumentLayout.Layout(document);

        AssertThat(result.Pages.Count).IsEqual(1);
        AssertThat(result.Pages[0].Regions[0].Lines.Count).IsGreater(0);
    }

    [TestCase]
    public void FlowDocumentReturnsOneGrowingPage()
    {
        var document = new TypographyDocument
        {
            LanguageTag = "zh-Hans",
            Mode = TypographyDocumentMode.Flow,
            FlowDirection = FlowDirection.Vertical,
            Page = new PageStyle
            {
                Size = new Vector2(300f, 1f),
                Padding = 0f,
            },
        };
        var region = new RegionLayout
        {
            WritingMode = WritingMode.HorizontalTb,
            BlockExtent = 280f,
            Expansion = RegionExpansion.GrowInline,
        };
        var paragraph = new ParagraphLayout();
        paragraph.Elements.Add(new DrawElement
        {
            Type = DrawElement.ElementType.Text,
            Text = string.Concat(System.Linq.Enumerable.Repeat("连续流排版页面高度由内容决定。", 10)),
            Font = ThemeDB.FallbackFont,
            FontSize = 16,
            Color = new Color(0.1f, 0.1f, 0.1f),
        });
        region.Paragraphs.Add(paragraph);
        document.Regions.Add(region);

        TypographyDocumentLayoutResult result = TypographyDocumentLayout.Layout(document);

        AssertThat(result.Pages.Count).IsEqual(1);
        AssertThat(result.Pages[0].Regions.Count).IsEqual(1);
        AssertThat(result.Pages[0].Regions[0].Lines.Count).IsGreater(1);
        AssertThat(result.ContentSize.Y).IsGreater(result.Pages[0].Regions[0].Lines[0].Height);
    }

    [TestCase]
    public void RegionsFlowAcrossColumnsAndPages()
    {
        var document = new TypographyDocument
        {
            LanguageTag = "zh-Hans",
            Page = new PageStyle
            {
                Size = new Vector2(360f, 240f),
                Padding = 16f,
                Columns = new ColumnStyle { Count = 2, Gap = 12f, Width = 140f },
            },
        };

        for (int i = 0; i < 3; i++)
        {
            var region = new RegionLayout
            {
                WritingMode = WritingMode.HorizontalTb,
                BlockExtent = 150f,
                InlineLimit = 200f,
                Expansion = RegionExpansion.Paginate,
            };

            var paragraph = new ParagraphLayout();
            paragraph.Elements.Add(new DrawElement
            {
                Type = DrawElement.ElementType.Text,
                Text = $"区块 {i + 1} 的内容，用来验证分栏与分页的流。",
                Font = ThemeDB.FallbackFont,
                FontSize = 16,
                Color = new Color(0.1f, 0.1f, 0.1f),
            });
            region.Paragraphs.Add(paragraph);
            document.Regions.Add(region);
        }

        TypographyDocumentLayoutResult result = TypographyDocumentLayout.Layout(document);

        AssertThat(result.Pages.Count).IsGreater(1);
        AssertThat(result.Pages[0].Regions.Count).IsGreater(1);
        AssertThat(result.Pages[0].Regions[0].ColumnIndex).IsEqual(0);
        AssertThat(result.Pages[0].Regions[1].ColumnIndex).IsEqual(1);
        AssertThat(result.Pages[0].Regions[1].Origin.X).IsEqual(168f);
        AssertThat(result.Pages[0].Regions[1].WritingMode).IsEqual(WritingMode.HorizontalTb);
        AssertThat(result.Pages[0].Regions[0].Lines[0].RegionIndex).IsEqual(0);
        AssertThat(result.Pages[1].Regions[0].Lines[0].RegionIndex).IsEqual(2);
    }

}
