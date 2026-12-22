using System.Collections.Generic;
using Godot;
using GodotNodeExtension.Component.Typography.Core;
using GodotNodeExtension.Component.Typography.Core.Model;
using SkiaSharp;

namespace GodotNodeExtension.Example.Typography;

/// <summary>
/// Draws every generated page of a document model as a page card, with its header, footer, body regions and text.
/// The page card has to apply each region's origin and each page's card position; the card is also used by the
/// language specification demos.
/// </summary>
[Tool]
public partial class DocumentPageCanvas : Control
{
    /// <summary>Text size used by the sample.</summary>
    [Export]
    public int FontSize { get; set; } = 18;

    /// <summary>Width of one page in content pixels.</summary>
    [Export]
    public float PageWidth { get; set; } = 1000f;

    /// <summary>Height of one page in content pixels.</summary>
    [Export]
    public float PageHeight { get; set; } = 1600f;

    /// <summary>Gap between page cards in screen pixels.</summary>
    [Export]
    public float PageGap { get; set; } = 24f;

    /// <summary>Scale applied to each page card.</summary>
    [Export]
    public float PageScale { get; set; } = 1f;

    /// <summary>Column slots in the page body.</summary>
    [Export]
    public int Columns { get; set; } = 2;

    /// <summary>Page margin around the type area, in pixels.</summary>
    [Export]
    public float PageMargin { get; set; } = 96f;

    /// <summary>Gap between column slots, in pixels.</summary>
    [Export]
    public float ColumnGap { get; set; } = 48f;

    /// <summary>Inner padding of each body region, in pixels.</summary>
    [Export]
    public float BodyPadding { get; set; } = 30f;

    /// <summary>Space after each body paragraph, in pixels.</summary>
    [Export]
    public float BodyParagraphSpacing { get; set; } = 14f;

    /// <summary>Inner padding of header/footer bands, in pixels.</summary>
    [Export]
    public float BandPadding { get; set; } = 16f;

    /// <summary>Gap between a band and the body, in pixels.</summary>
    [Export]
    public float BandGap { get; set; } = 24f;

    /// <summary>Number of excerpt paragraphs to use; 0 uses the whole file.</summary>
    [Export]
    public int ParagraphLimit { get; set; }

    /// <summary>Number of chapters to use; 0 uses the whole file.</summary>
    [Export]
    public int ChapterLimit { get; set; }

    /// <summary>Load and lay out one chapter at a time as the gallery approaches the bottom.</summary>
    [Export]
    public bool LazyChapters { get; set; }

    /// <summary>Plain-text book asset, split into chapters by the example before layout.</summary>
    [Export]
    public string BookTextPath { get; set; } =
        "res://Example/Typography/Data/journey-to-the-west.txt";

    /// <summary>Language-specification sample to lay out as a self-explanatory document, or -1 for the book.</summary>
    [Export]
    public int SpecSample { get; set; } = -1;

    /// <summary>BCP-47 language tag used by <see cref="SpecSample"/>.</summary>
    [Export]
    public string SpecLanguageTag { get; set; } = "zh-Hans";

    /// <summary>Whether the gallery wraps the body in cover and back-cover sections.</summary>
    [Export]
    public bool BookSections { get; set; }

    /// <summary>Whether a generated table of contents is inserted between the cover and body.</summary>
    [Export]
    public bool IncludeToc { get; set; }

    /// <summary>Writing mode of the body regions; headers, footers and covers stay horizontal.</summary>
    [Export]
    public WritingMode WritingMode { get; set; } = WritingMode.HorizontalTb;

    /// <summary>Draw element boxes, line boxes, baselines and annotation geometry over the page.</summary>
    [Export]
    public bool DebugOverlay { get; set; }

    /// <summary>Optional scene switch that toggles <see cref="DebugOverlay"/>.</summary>
    [Export]
    public CheckBox? OverlayToggle { get; set; }

    private TypographyDocumentLayoutResult? _document;
    private SKBitmap? _bitmap;
    private ImageTexture? _texture;
    private ScrollContainer? _scroll;
    private float _lastScroll = -1f;
    private int _streamedChapters = -1;
    private bool _buildingDocument;

    /// <summary>Number of pages the gallery laid out; 0 before the first build.</summary>
    public int PageCount => _document?.Pages.Count ?? 0;

    /// <summary>The document result the gallery is drawing, or null before the first build.</summary>
    public TypographyDocumentLayoutResult? Document => _document;

    /// <inheritdoc/>
    public override void _Ready()
    {
        _scroll = GetParent() as ScrollContainer;
        if (OverlayToggle is not null)
        {
            OverlayToggle.ButtonPressed = DebugOverlay;
            OverlayToggle.Toggled += pressed =>
            {
                DebugOverlay = pressed;
                QueueRedraw();
            };
        }

        BuildDocument();
        SetProcess(true);
    }

    /// <inheritdoc/>
    public override void _Process(double delta)
    {
        if (_scroll is null || _buildingDocument)
            return;

        float scroll = _scroll.ScrollVertical;

        if (LazyChapters && IsNearBottom(scroll))
        {
            LoadNextChapter();
            return;
        }

        if (Mathf.IsEqualApprox(scroll, _lastScroll))
            return;

        _lastScroll = scroll;
        QueueRedraw();
    }

    private bool IsNearBottom(float scroll)
    {
        if (_scroll is null)
            return false;

        VScrollBar bar = _scroll.GetVScrollBar();
        if (!bar.Visible || bar.MaxValue <= bar.Page)
            return false;

        float threshold = PageHeight * PageScale * 1.5f;
        return scroll >= bar.MaxValue - bar.Page - threshold;
    }

    private void LoadNextChapter()
    {
        if (_buildingDocument)
            return;

        List<BookChapter> all = BookTextLoader.Load(BookTextPath);
        int total = ChapterLimit > 0 ? Mathf.Min(ChapterLimit, all.Count) : all.Count;

        if (_streamedChapters < 0)
            _streamedChapters = 1;

        if (_streamedChapters >= total)
            return;

        _streamedChapters++;
        BuildDocument();
    }

    /// <inheritdoc/>
    public override void _Notification(int what)
    {
        if (what == (int)NotificationResized && IsNodeReady())
            QueueRedraw();
    }

    /// <inheritdoc/>
    public override Vector2 _GetMinimumSize()
    {
        if (_document is null || _document.Pages.Count == 0)
            return new Vector2(PageWidth * PageScale, PageHeight * PageScale);

        float width = PageWidth;
        float height = 0f;
        foreach (TypographyPageLayout page in _document.Pages)
        {
            width = Mathf.Max(width, page.Size.X);
            height += page.Size.Y * PageScale;
        }

        height += (_document.Pages.Count - 1) * PageGap;
        return new Vector2(width * PageScale, height);
    }

    /// <inheritdoc/>
    public override void _Draw()
    {
        if (_document is null || _document.Pages.Count == 0)
            return;

        int width = Mathf.Clamp((int)Mathf.Ceil(_GetMinimumSize().X), 8, 4096);
        float viewHeight = _scroll?.Size.Y ?? Size.Y;
        int height = Mathf.Clamp((int)Mathf.Ceil(viewHeight), 8, 4096);


        if (_bitmap is null || _bitmap.Width != width || _bitmap.Height != height)
        {
            _bitmap?.Dispose();
            _bitmap = new SKBitmap(new SKImageInfo(width, height, SKColorType.Rgba8888, SKAlphaType.Premul));
        }

        using var canvas = new SKCanvas(_bitmap);
        canvas.Clear(new SKColor(0x12, 0x15, 0x1A));
        float viewTop = _scroll?.ScrollVertical ?? 0;
        float cardY = 0f;

        for (int index = 0; index < _document.Pages.Count; index++)
        {
            TypographyPageLayout page = _document.Pages[index];
            float cardHeight = page.Size.Y * PageScale;
            float y = cardY - viewTop;
            cardY += cardHeight + PageGap;

            if (y + cardHeight < -PageGap || y > viewHeight + PageGap)
                continue;

            canvas.Save();
            canvas.Translate(0f, y);
            canvas.Scale(PageScale);
            DrawPage(canvas, page, WritingMode != WritingMode.HorizontalTb, DebugOverlay);
            canvas.Restore();
        }

        _texture ??= new ImageTexture();
        _texture.SetImage(Image.CreateFromData(
            width, height, false, Image.Format.Rgba8, _bitmap.GetPixelSpan().ToArray()));
        DrawTexture(_texture, new Vector2(0f, viewTop));
    }

    private static void DrawPage(SKCanvas canvas, TypographyPageLayout page, bool vertical, bool debugOverlay)
    {
        using var pageFill = new SKPaint();
        pageFill.IsAntialias = true;
        pageFill.Style = SKPaintStyle.Fill;
        pageFill.Color = new SKColor(0xF3, 0xF0, 0xE9);
        canvas.DrawRect(new SKRect(0f, 0f, page.Size.X, page.Size.Y), pageFill);

        using var frame = new SKPaint();
        frame.IsAntialias = false;
        frame.Style = SKPaintStyle.Stroke;
        frame.StrokeWidth = 1f;
        frame.Color = new SKColor(0x8A, 0x93, 0xA6);
        canvas.DrawRect(new SKRect(0.5f, 0.5f, page.Size.X - 0.5f, page.Size.Y - 0.5f), frame);

        using var bandFrame = new SKPaint();
        bandFrame.IsAntialias = false;
        bandFrame.Style = SKPaintStyle.Stroke;
        bandFrame.StrokeWidth = 1f;
        bandFrame.Color = new SKColor(0xC0, 0x8A, 0x4A);

        canvas.Save();
        canvas.ClipRect(new SKRect(0f, 0f, page.Size.X, page.Size.Y));

        if (page.Header is { } header)
        {
            DrawRegion(canvas, header, bandFrame);
            DrawRegionText(canvas, header, vertical: false, debugOverlay);
        }

        foreach (TypographyRegionLayout region in page.Regions)
        {
            DrawRegion(canvas, region, frame);
            DrawRegionText(canvas, region, vertical, debugOverlay);
        }

        if (page.Footer is { } footer)
        {
            DrawRegion(canvas, footer, bandFrame);
            DrawRegionText(canvas, footer, vertical: false, debugOverlay);
        }

        DrawRule(canvas, page.HeaderRule);
        DrawRule(canvas, page.FooterRule);
        canvas.Restore();
    }

    private static void DrawRegion(SKCanvas canvas, TypographyRegionLayout region, SKPaint paint)
    {
        float left = region.WritingMode == WritingMode.HorizontalTb
            ? region.Origin.X
            : region.Origin.X - region.Size.X;

        canvas.DrawRect(
            new SKRect(left, region.Origin.Y, left + region.Size.X, region.Origin.Y + region.Size.Y),
            paint);
    }

    private static void DrawRegionText(SKCanvas canvas, TypographyRegionLayout region, bool vertical, bool debugOverlay)
    {
        canvas.Save();

        if (vertical)
        {
            canvas.ClipRect(new SKRect(
                region.Origin.X - region.Size.X - region.Overflow,
                region.Origin.Y,
                region.Origin.X,
                region.Origin.Y + region.Size.Y));
        }
        else
        {
            canvas.ClipRect(new SKRect(
                region.Origin.X,
                region.Origin.Y,
                region.Origin.X + region.Size.X,
                region.Origin.Y + region.Size.Y + region.Overflow));
        }

        DrawBandText(canvas, region, vertical, debugOverlay);
        canvas.Restore();
    }

    private static void DrawRule(SKCanvas canvas, TypographyPageRule? rule)
    {
        if (rule is null)
            return;

        using var paint = new SKPaint();
        paint.IsAntialias = false;
        paint.Style = SKPaintStyle.Stroke;
        paint.StrokeWidth = rule.Thickness;
        paint.Color = new SKColor(
            (byte)(rule.Color.R * 255f),
            (byte)(rule.Color.G * 255f),
            (byte)(rule.Color.B * 255f));
        canvas.DrawLine(rule.Start.X, rule.Start.Y, rule.End.X, rule.End.Y, paint);
    }

    private static void DrawBandText(SKCanvas canvas, TypographyRegionLayout region, bool vertical, bool debugOverlay)
    {
        foreach (LayoutLine line in region.Lines)
        {
            foreach (LayoutElement element in line.Elements)
            {
                if (element.GlyphRun is not { } run)
                    continue;

                using var paint = new SKPaint();
                paint.IsAntialias = true;
                paint.Color = new SKColor(
                    (byte)(element.Color.R * 255f),
                    (byte)(element.Color.G * 255f),
                    (byte)(element.Color.B * 255f));

                if (vertical)
                    DrawVerticalRun(canvas, element, run, region.Origin, region.FlowOffset, paint);
                else
                    DrawHorizontalRun(
                        canvas,
                        run,
                        region.Origin.X,
                        region.Origin.Y - region.FlowOffset,
                        paint);
            }
        }

        if (debugOverlay)
            DrawOverlay(canvas, region, vertical);
    }

    private static void DrawOverlay(SKCanvas canvas, TypographyRegionLayout region, bool vertical)
    {
        using var box = new SKPaint();
        box.IsAntialias = false;
        box.Style = SKPaintStyle.Stroke;
        box.StrokeWidth = 1f;
        box.Color = new SKColor(0x4A, 0xA8, 0xFF, 0xCC);

        using var baseline = new SKPaint();
        baseline.IsAntialias = false;
        baseline.Style = SKPaintStyle.Stroke;
        baseline.StrokeWidth = 1f;
        baseline.Color = new SKColor(0x59, 0xD6, 0x7A, 0xDD);

        using var guide = new SKPaint();
        guide.IsAntialias = false;
        guide.Style = SKPaintStyle.Stroke;
        guide.StrokeWidth = 1f;
        guide.Color = new SKColor(0xF2, 0xC9, 0x4C, 0x88);

        using var annotation = new SKPaint();
        annotation.IsAntialias = false;
        annotation.Style = SKPaintStyle.Stroke;
        annotation.StrokeWidth = 1f;
        annotation.Color = new SKColor(0xFF, 0x9F, 0x43, 0xDD);

        foreach (LayoutLine line in region.Lines)
        {
            if (!vertical)
            {
                float top = region.Origin.Y + line.Y - region.FlowOffset;
                canvas.DrawRect(
                    new SKRect(
                        region.Origin.X + line.LineLeft,
                        top,
                        region.Origin.X + line.LineRight,
                        top + line.Height),
                    guide);
            }

            foreach (LayoutElement element in line.Elements)
            {
                SKRect elementBox;
                if (vertical)
                {
                    float block = element.Position.X - region.FlowOffset;
                    float left = region.Origin.X - block - element.Size.X;
                    float top = region.Origin.Y + element.Position.Y;
                    elementBox = new SKRect(left, top, left + element.Size.X, top + element.Size.Y);
                }
                else
                {
                    float left = region.Origin.X + element.Position.X;
                    float top = region.Origin.Y + element.Position.Y - region.FlowOffset;
                    elementBox = new SKRect(left, top, left + element.Size.X, top + element.Size.Y);
                }

                canvas.DrawRect(elementBox, box);

                if (!float.IsNaN(element.BaselineY))
                {
                    if (vertical)
                    {
                        float x = region.Origin.X - (element.BaselineY - region.FlowOffset);
                        canvas.DrawLine(x, elementBox.Top, x, elementBox.Bottom, baseline);
                    }
                    else
                    {
                        float y = region.Origin.Y + element.BaselineY - region.FlowOffset;
                        canvas.DrawLine(elementBox.Left, y, elementBox.Right, y, baseline);
                    }
                }

                if (element.Ruby is { } ruby)
                {
                    if (ruby.Orientation == RubyOrientation.Vertical)
                    {
                        float x = region.Origin.X - (ruby.X - region.FlowOffset);
                        float y = region.Origin.Y + ruby.BaselineY;
                        canvas.DrawRect(
                            new SKRect(x - ruby.BandWidth * 0.5f, y + ruby.InkStart,
                                x + ruby.BandWidth * 0.5f, y + ruby.InkEnd), annotation);
                    }
                    else
                    {
                        float x = region.Origin.X + ruby.X;
                        float y = region.Origin.Y + ruby.BaselineY - region.FlowOffset;
                        canvas.DrawRect(
                            new SKRect(x + ruby.InkStart, y - ruby.BandWidth,
                                x + ruby.InkEnd, y), annotation);
                    }
                }

                if (element.Emphasis is { } emphasis)
                {
                    float x = region.Origin.X + emphasis.X - emphasis.Size * 0.5f;
                    float y = region.Origin.Y + emphasis.CenterY - region.FlowOffset - emphasis.Size * 0.5f;
                    canvas.DrawRect(
                        new SKRect(x, y, x + emphasis.Size, y + emphasis.Size), annotation);
                }
            }
        }
    }

    private static void DrawHorizontalRun(
        SKCanvas canvas, GlyphRun run, float offsetX, float offsetY, SKPaint paint)
    {
        int index = 0;

        while (index < run.Glyphs.Length)
        {
            ulong fontId = run.Glyphs[index].FontId;
            int start = index;

            while (index < run.Glyphs.Length && run.Glyphs[index].FontId == fontId)
                index++;

            int count = index - start;

            if (!FontCatalog.Shared.TryGetTypeface(fontId, out SKTypeface? face) || face is null)
                continue;

            using var font = new SKFont(face, run.FontSize);
            var glyphIds = new List<ushort>(count);
            var positions = new List<SKPoint>(count);
            float pen = run.Origin.X + offsetX;
            float baseline = run.Origin.Y + offsetY;

            for (int i = start; i < start + count; i++)
            {
                Glyph glyph = run.Glyphs[i];
                glyphIds.Add(glyph.Id <= ushort.MaxValue ? (ushort)glyph.Id : (ushort)0);
                positions.Add(new SKPoint(pen + glyph.OffsetX, baseline + glyph.OffsetY));
                pen += glyph.Advance;
            }

            using var builder = new SKTextBlobBuilder();
            builder.AddPositionedRun([.. glyphIds], font, [.. positions]);

            if (builder.Build() is { } blob)
            {
                canvas.DrawText(blob, 0f, 0f, paint);
                blob.Dispose();
            }
        }
    }

    private static void DrawVerticalRun(
        SKCanvas canvas,
        in LayoutElement element,
        GlyphRun run,
        Vector2 origin,
        float flowOffset,
        SKPaint paint)
    {
        float crossOffset = run.Rotation == GlyphRotation.ClockwiseQuarter ? run.FontSize * 0.375f : 0f;
        float block = flowOffset - element.Position.X;
        float column = origin.X - block - (element.Size.X * 0.5f) - crossOffset;
        float inlineStart = element.Position.Y + origin.Y;

        int index = 0;

        while (index < run.Glyphs.Length)
        {
            ulong fontId = run.Glyphs[index].FontId;
            int start = index;

            while (index < run.Glyphs.Length && run.Glyphs[index].FontId == fontId)
                index++;

            int count = index - start;

            if (!FontCatalog.Shared.TryGetTypeface(fontId, out SKTypeface? face) || face is null)
                continue;

            using var font = new SKFont(face, run.FontSize);

            if (run.Rotation == GlyphRotation.ClockwiseQuarter)
            {
                float pen = inlineStart;

                for (int i = start; i < start + count; i++)
                {
                    Glyph glyph = run.Glyphs[i];

                    if (glyph.Id <= ushort.MaxValue && font.GetGlyphPath((ushort)glyph.Id) is { } path)
                    {
                        canvas.Save();
                        canvas.Translate(column + glyph.OffsetX, pen - glyph.OffsetY);
                        canvas.RotateDegrees(90f);
                        canvas.DrawPath(path, paint);
                        canvas.Restore();
                        path.Dispose();
                    }

                    pen += glyph.Advance;
                }

                continue;
            }

            var glyphIds = new List<ushort>(count);
            var positions = new List<SKPoint>(count);
            float glyphPen = inlineStart;

            for (int i = start; i < start + count; i++)
            {
                Glyph glyph = run.Glyphs[i];
                glyphIds.Add(glyph.Id <= ushort.MaxValue ? (ushort)glyph.Id : (ushort)0);
                positions.Add(new SKPoint(column + glyph.OffsetX, glyphPen - glyph.OffsetY));
                glyphPen += glyph.Advance;
            }

            using var builder = new SKTextBlobBuilder();
            builder.AddPositionedRun([.. glyphIds], font, [.. positions]);

            if (builder.Build() is { } blob)
            {
                canvas.DrawText(blob, 0f, 0f, paint);
                blob.Dispose();
            }
        }
    }

    private void BuildDocument()
    {
        _buildingDocument = true;

        if (LazyChapters && _streamedChapters < 0)
            _streamedChapters = 1;

        if (SpecSample >= 0)
        {
            BuildSpecDocument();
            return;
        }

        DrawElement[] resolved = [.. BuildNovelElements(LazyChapters ? _streamedChapters : -1)];
        FontCatalog.Shared.EnsureResolved(resolved);

        float padding = PageMargin;
        int columns = Mathf.Max(1, Columns);
        float gap = ColumnGap;
        float columnWidth = (PageWidth - (padding * 2f) - (gap * (columns - 1))) / columns;
        const float headerExtent = 56f;
        const float footerExtent = 48f;
        float bodyHeight = PageHeight - (padding * 2f) - headerExtent - footerExtent
            - (BandGap * 2f);

        var header = new PageBandStyle
        {
            Extent = headerExtent,
            Padding = BandPadding,
            Gap = BandGap,
            Separator = new PageSeparatorStyle { Enabled = true, Offset = 4f },
        };
        header.Paragraphs.Add(TextParagraph(
            "Typography · 文档模型", 12, new Color(0.25f, 0.28f, 0.34f)));

        var footer = new PageBandStyle
        {
            Extent = footerExtent,
            Padding = BandPadding,
            Gap = BandGap,
            Separator = new PageSeparatorStyle { Enabled = true },
        };
        var footerParagraph = new ParagraphLayout();
        footerParagraph.Elements.Add(TextElement("第 ", 12, new Color(0.25f, 0.28f, 0.34f)));
        footerParagraph.Elements.Add(TextElement(
            "页码", 12, new Color(0.25f, 0.28f, 0.34f), PageFieldKind.CurrentPage));
        footerParagraph.Elements.Add(TextElement(" 页", 12, new Color(0.25f, 0.28f, 0.34f)));
        footer.Paragraphs.Add(footerParagraph);

        var bodyPage = new PageStyle
        {
            Size = new Vector2(PageWidth, PageHeight),
            Padding = padding,
            Columns = new ColumnStyle { Count = columns, Gap = gap },
            Header = header,
            Footer = footer,
        };

        var document = new TypographyDocument
        {
            LanguageTag = "zh-Hans",
            Numbering = new PageNumberingStyle { Mode = PageNumberMode.Restart },
            Page = bodyPage,
        };

        var plainPage = new PageStyle
        {
            Size = new Vector2(PageWidth, PageHeight),
            Padding = padding,
            Columns = new ColumnStyle { Count = 1 },
        };

        if (!BookSections)
        {
            AddBodyRegions(document.Regions, resolved, columnWidth, bodyHeight, WritingMode);
        }
        else
        {
            var cover = new DocumentSection
            {
                Role = "cover",
                Title = "封面",
                Numbering = new PageNumberingStyle { Mode = PageNumberMode.None, CountInTotal = false },
                Page = plainPage,
                Furniture = new PageFurniturePolicy(),
            };
            cover.Regions.Add(CoverRegion("Typography", "文档模型 · 分页与分栏", 40));

            var body = new DocumentSection
            {
                Role = "body",
                Title = "正文",
                Numbering = new PageNumberingStyle { Mode = PageNumberMode.Restart },
                Page = bodyPage,
            };
            AddBodyRegions(body.Regions, resolved, columnWidth, bodyHeight, WritingMode);

            var backCover = new DocumentSection
            {
                Role = "back-cover",
                Title = "封底",
                Numbering = new PageNumberingStyle { Mode = PageNumberMode.None, CountInTotal = false },
                Page = plainPage,
                Furniture = new PageFurniturePolicy(),
            };
            backCover.Regions.Add(CoverRegion("Typographic layout", "Region · Page · Column", 24));

            document.Sections.Add(cover);
            document.Sections.Add(body);
            document.Sections.Add(backCover);
        }

        if (IncludeToc && document.Sections.Count > 0)
        {
            // The host is responsible for the TOC content. Insert it between cover and body, then repeat until
            // the heading page labels stop moving; inserting a TOC page can change the body's page map.
            TypographyDocumentLayoutResult current = TypographyDocumentLayout.Layout(document);
            string signature = HeadingSignature(current.Headings);
            int tocIndex = Mathf.Min(1, document.Sections.Count);

            for (int attempt = 0; attempt < 5; attempt++)
            {
                var toc = CreateTocSection(current.Headings, plainPage);

                if (tocIndex < document.Sections.Count && document.Sections[tocIndex].Role == "toc")
                    document.Sections[tocIndex] = toc;
                else
                    document.Sections.Insert(tocIndex, toc);

                TypographyDocumentLayoutResult next = TypographyDocumentLayout.Layout(document);
                string nextSignature = HeadingSignature(next.Headings);

                if (nextSignature == signature)
                {
                    current = next;
                    break;
                }

                current = next;
                signature = nextSignature;
            }

            _document = current;
        }
        else
        {
            _document = TypographyDocumentLayout.Layout(document);
        }

        Vector2 minimum = _GetMinimumSize();
        CustomMinimumSize = minimum;
        Size = minimum;
        UpdateMinimumSize();
        QueueRedraw();
        _buildingDocument = false;
    }

    private static string HeadingSignature(IReadOnlyList<TypographyHeading> headings)
    {
        var builder = new System.Text.StringBuilder();
        foreach (TypographyHeading heading in headings)
            builder.Append(heading.Id).Append('|').Append(heading.Text).Append('|').Append(heading.PageLabel).Append('\n');

        return builder.ToString();
    }

    private DocumentSection CreateTocSection(
        IReadOnlyList<TypographyHeading> headings,
        PageStyle plainPage)
    {
        var section = new DocumentSection
        {
            Role = "toc",
            Title = "目录",
            Numbering = new PageNumberingStyle
            {
                Mode = PageNumberMode.LowerRoman,
                CountInTotal = false,
            },
            Page = plainPage,
            Furniture = new PageFurniturePolicy(),
        };

        var region = new RegionLayout
        {
            WritingMode = WritingMode.HorizontalTb,
            BlockExtent = PageWidth - (PageMargin * 2f),
            InlineLimit = PageHeight - (PageMargin * 2f),
            Padding = BodyPadding,
            Expansion = RegionExpansion.GrowInline,
        };

        var title = new ParagraphLayout();
        title.Elements.Add(TextElement("目录", 24, new Color(0.10f, 0.12f, 0.16f)));
        region.Paragraphs.Add(title);

        foreach (TypographyHeading heading in headings)
        {
            var entry = new ParagraphLayout();
            string label = heading.PageLabel ?? "?";
            entry.Elements.Add(TextElement(
                $"{heading.Text}    {label}", 14, new Color(0.20f, 0.23f, 0.28f)));
            region.Paragraphs.Add(entry);
        }

        section.Regions.Add(region);
        return section;
    }

    private void AddBodyRegions(
        List<RegionLayout> regions,
        DrawElement[] elements,
        float columnWidth,
        float bodyHeight,
        WritingMode writingMode)
    {
        var region = new RegionLayout
        {
            WritingMode = writingMode,
            BlockExtent = columnWidth,
            InlineLimit = bodyHeight,
            Padding = BodyPadding,
            ParagraphSpacing = BodyParagraphSpacing,
            Expansion = RegionExpansion.Paginate,
        };

        var heading = new ParagraphLayout
        {
            HeadingId = "document-title",
            HeadingLevel = 1,
            HeadingText = "西游记 · 第一回",
        };
        heading.Elements.Add(TextElement(
            "西游记 · 第一回", 24, new Color(0.10f, 0.12f, 0.16f)));
        region.Paragraphs.Add(heading);

        var paragraph = new ParagraphLayout();
        paragraph.Elements.AddRange(elements);
        region.Paragraphs.Add(paragraph);
        regions.Add(region);
    }

    private DrawElement[] BuildSpecElements(TypographySpecDocuments.SampleId sample) =>
        [.. TypographySpecDocuments.Build(sample, ThemeDB.FallbackFont, FontSize, Colors.Black)];

    private void BuildSpecDocument()
    {
        var sample = (TypographySpecDocuments.SampleId)SpecSample;
        DrawElement[] horizontal = BuildSpecElements(sample);
        DrawElement[]? vertical = TypographySpecDocuments.VerticalVariant(sample) is { } variant
            ? BuildSpecElements(variant)
            : null;
        FontCatalog.Shared.EnsureResolved(horizontal);
        if (vertical is not null)
            FontCatalog.Shared.EnsureResolved(vertical);

        float padding = PageMargin;
        int columns = Mathf.Max(1, Columns);
        float gap = ColumnGap;
        float columnWidth = (PageWidth - (padding * 2f) - (gap * (columns - 1))) / columns;
        var page = new PageStyle
        {
            Size = new Vector2(PageWidth, 1f),
            Padding = padding,
            Columns = new ColumnStyle { Count = 1 },
        };
        var document = new TypographyDocument
        {
            LanguageTag = SpecLanguageTag,
            Mode = TypographyDocumentMode.Flow,
            FlowDirection = FlowDirection.Vertical,
            Page = page,
        };
        AddSpecFlowRegion(document.Regions, horizontal, columnWidth, WritingMode.HorizontalTb, null);
        if (vertical is not null)
            AddSpecFlowRegion(document.Regions, vertical, columnWidth, WritingMode.VerticalRl, PageHeight - (padding * 2f));

        _document = TypographyDocumentLayout.Layout(document);
        Vector2 minimum = _GetMinimumSize();
        CustomMinimumSize = minimum;
        Size = minimum;
        UpdateMinimumSize();
        QueueRedraw();
        _buildingDocument = false;
    }

    private void AddSpecFlowRegion(
        List<RegionLayout> regions,
        DrawElement[] elements,
        float columnWidth,
        WritingMode writingMode,
        float? inlineLimit)
    {
        var region = new RegionLayout
        {
            WritingMode = writingMode,
            BlockExtent = columnWidth,
            InlineLimit = inlineLimit,
            Padding = BodyPadding,
            ParagraphSpacing = BodyParagraphSpacing,
            Expansion = RegionExpansion.GrowInline,
        };
        var paragraph = new ParagraphLayout();
        paragraph.Elements.AddRange(elements);
        region.Paragraphs.Add(paragraph);
        regions.Add(region);
    }

    private RegionLayout CoverRegion(string title, string subtitle, int titleSize)
    {
        var region = new RegionLayout
        {
            WritingMode = WritingMode.HorizontalTb,
            BlockExtent = PageWidth - (PageMargin * 2f),
            InlineLimit = PageHeight - (PageMargin * 2f),
            Padding = BodyPadding,
            Expansion = RegionExpansion.GrowInline,
        };

        var titleParagraph = new ParagraphLayout();
        titleParagraph.Elements.Add(TextElement(title, titleSize, new Color(0.10f, 0.12f, 0.16f)));
        region.Paragraphs.Add(titleParagraph);

        var subtitleParagraph = new ParagraphLayout();
        subtitleParagraph.Elements.Add(TextElement(subtitle, 16, new Color(0.35f, 0.38f, 0.44f)));
        region.Paragraphs.Add(subtitleParagraph);
        return region;
    }

    private List<DrawElement> BuildNovelElements(int windowedChapterCount = -1)
    {
        List<BookChapter> chapters = BookTextLoader.Load(BookTextPath);
        int chapterCount = ChapterLimit > 0 ? Mathf.Min(ChapterLimit, chapters.Count) : chapters.Count;

        if (windowedChapterCount >= 0)
            chapterCount = Mathf.Min(chapterCount, windowedChapterCount);
        var paragraphs = new List<string>();

        for (int chapter = 0; chapter < chapterCount; chapter++)
        {
            paragraphs.Add(chapters[chapter].Title);
            paragraphs.AddRange(chapters[chapter].Paragraphs);
        }

        int count = ParagraphLimit > 0 ? Mathf.Min(ParagraphLimit, paragraphs.Count) : paragraphs.Count;
        var elements = new List<DrawElement>(count * 2);

        for (int i = 0; i < count; i++)
        {
            if (i > 0)
                elements.Add(new DrawElement { Type = DrawElement.ElementType.Text, IsParagraphBreak = true });

            elements.Add(TextElement(paragraphs[i], FontSize, Colors.Black));
        }

        return elements;
    }

    private static ParagraphLayout TextParagraph(string text, int size, Color color)
    {
        var paragraph = new ParagraphLayout();
        paragraph.Elements.Add(TextElement(text, size, color));
        return paragraph;
    }

    private static DrawElement TextElement(
        string text,
        int size,
        Color color,
        PageFieldKind? field = null)
    {
        var element = new DrawElement
        {
            Type = DrawElement.ElementType.Text,
            Text = text,
            PageField = field,
            Font = ThemeDB.FallbackFont,
            FontSize = size,
            Color = color,
        };
        FontCatalog.Shared.EnsureResolved(ref element);
        return element;
    }
}
