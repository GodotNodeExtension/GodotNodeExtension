namespace GodotNodeExtension.Component.Typography.Core.Model;

/// <summary>
/// Soft typography requirements: the optional, convention-driven rules a caller wants the layout and linter to
/// follow. Every value is nullable; <c>null</c> means "inherit the language default". Explicit values override the
/// language, and explicit zero/false turns a rule off.
/// <para>
/// This is not a rendering theme and it is not geometry. Page size, region extents, text and fonts stay in their
/// own models; this object only answers "which conventions should be honoured here".
/// </para>
/// </summary>
public sealed class TypographyRequirements
{
    /// <summary>First-line indent in character widths; 0 turns it off, null inherits.</summary>
    public int? FirstLineIndent { get; init; }

    /// <summary>Whether CJK line-start/line-end prohibition applies.</summary>
    public bool? EnableLineProhibition { get; init; }

    /// <summary>How strict the prohibition rules are.</summary>
    public ProhibitionLevel? ProhibitionLevel { get; init; }

    /// <summary>Whether to insert a gap between CJK and Latin runs.</summary>
    public bool? EnableCjkLatinSpacing { get; init; }

    /// <summary>Width of the CJK/Latin gap in ems.</summary>
    public float? CjkLatinSpacingEm { get; init; }

    /// <summary>Lower bound of the CJK/Latin gap in ems when a line compresses.</summary>
    public float? CjkLatinSpacingMinEm { get; init; }

    /// <summary>Upper bound of the CJK/Latin gap in ems when a line stretches.</summary>
    public float? CjkLatinSpacingMaxEm { get; init; }

    /// <summary>Whether punctuation may be squeezed to fit a line.</summary>
    public bool? EnablePunctuationCompression { get; init; }

    /// <summary>What happens to punctuation that ends a line.</summary>
    public LineEndPunctuationPolicy? LineEndPunctuation { get; init; }

    /// <summary>Whether punctuation may hang past the line's end edge.</summary>
    public HangingPunctuationPolicy? HangingPunctuation { get; init; }

    /// <summary>Whether an opening bracket at the head of a line may lose its empty leading half.</summary>
    public bool? HalfWidthOpeningBracketAtLineHead { get; init; }

    /// <summary>Whether pause and stop marks are centred in their em box.</summary>
    public bool? CentredPunctuation { get; init; }

    /// <summary>Whether automatic hyphenation is applied.</summary>
    public bool? EnableHyphenation { get; init; }

    /// <summary>Whether the language's display forms are applied.</summary>
    public bool? EnableLetterformSubstitution { get; init; }

    /// <summary>Paragraph alignment default.</summary>
    public TextAlignment? Alignment { get; init; }

    /// <summary>Space after each paragraph in pixels, distinct from line spacing; null keeps the request default.</summary>
    public float? ParagraphSpacing { get; init; }

    /// <summary>Minimum lines before a page break inside a paragraph; 0 turns the rule off.</summary>
    public int? Orphans { get; init; }

    /// <summary>Minimum lines after a page break inside a paragraph; 0 turns the rule off.</summary>
    public int? Widows { get; init; }

    /// <summary>Whether a heading stays with at least one following line.</summary>
    public bool? KeepWithNext { get; init; }

    /// <summary>Whether a heading may sit at the bottom of a page without following text.</summary>
    public bool? HeadingAtPageBottom { get; init; }

    /// <summary>Whether pages are filled to the bottom or allowed to be ragged.</summary>
    public PageFillPolicy? PageFill { get; init; }

    /// <summary>Whether a page may exceed its page box to resolve a break.</summary>
    public bool? AllowPageOverfull { get; init; }

    /// <summary>Where inline annotations are placed relative to the base text.</summary>
    public RubyPlacement? RubyPlacement { get; init; }

    /// <summary>Whether annotations run along the line or down a column.</summary>
    public RubyOrientation? RubyOrientation { get; init; }

    /// <summary>Smallest gap between neighbouring annotations in ems; 0 turns the rule off.</summary>
    public float? MinimumAnnotationGapEm { get; init; }

    /// <summary>Whether a long annotation at a line head spreads the base text instead of pushing it in.</summary>
    public bool? SpreadRubyBaseAtLineStart { get; init; }

    /// <summary>Which side of the base text carries emphasis marks.</summary>
    public EmphasisSide? EmphasisSide { get; init; }

    /// <summary>Emphasis mark size in ems.</summary>
    public float? EmphasisMarkSizeEm { get; init; }

    /// <summary>Baseline used when an element and its paragraph state no other.</summary>
    public BaselineKind? Baseline { get; init; }

    /// <summary>
    /// Layer these requirements over a lower-priority set. Every non-null value here wins; null inherits from
    /// <paramref name="lower"/>. The language profile supplies the final defaults later.
    /// </summary>
    /// <param name="lower">Requirements with lower priority, or null.</param>
    /// <returns>A new requirements value.</returns>
    public TypographyRequirements Merge(TypographyRequirements? lower) =>
        new()
        {
            FirstLineIndent = FirstLineIndent ?? lower?.FirstLineIndent,
            EnableLineProhibition = EnableLineProhibition ?? lower?.EnableLineProhibition,
            ProhibitionLevel = ProhibitionLevel ?? lower?.ProhibitionLevel,
            EnableCjkLatinSpacing = EnableCjkLatinSpacing ?? lower?.EnableCjkLatinSpacing,
            CjkLatinSpacingEm = CjkLatinSpacingEm ?? lower?.CjkLatinSpacingEm,
            CjkLatinSpacingMinEm = CjkLatinSpacingMinEm ?? lower?.CjkLatinSpacingMinEm,
            CjkLatinSpacingMaxEm = CjkLatinSpacingMaxEm ?? lower?.CjkLatinSpacingMaxEm,
            EnablePunctuationCompression = EnablePunctuationCompression ?? lower?.EnablePunctuationCompression,
            LineEndPunctuation = LineEndPunctuation ?? lower?.LineEndPunctuation,
            HangingPunctuation = HangingPunctuation ?? lower?.HangingPunctuation,
            HalfWidthOpeningBracketAtLineHead =
                HalfWidthOpeningBracketAtLineHead ?? lower?.HalfWidthOpeningBracketAtLineHead,
            CentredPunctuation = CentredPunctuation ?? lower?.CentredPunctuation,
            EnableHyphenation = EnableHyphenation ?? lower?.EnableHyphenation,
            EnableLetterformSubstitution =
                EnableLetterformSubstitution ?? lower?.EnableLetterformSubstitution,
            Alignment = Alignment ?? lower?.Alignment,
            ParagraphSpacing = ParagraphSpacing ?? lower?.ParagraphSpacing,
            Orphans = Orphans ?? lower?.Orphans,
            Widows = Widows ?? lower?.Widows,
            KeepWithNext = KeepWithNext ?? lower?.KeepWithNext,
            HeadingAtPageBottom = HeadingAtPageBottom ?? lower?.HeadingAtPageBottom,
            PageFill = PageFill ?? lower?.PageFill,
            AllowPageOverfull = AllowPageOverfull ?? lower?.AllowPageOverfull,
            RubyPlacement = RubyPlacement ?? lower?.RubyPlacement,
            RubyOrientation = RubyOrientation ?? lower?.RubyOrientation,
            MinimumAnnotationGapEm = MinimumAnnotationGapEm ?? lower?.MinimumAnnotationGapEm,
            SpreadRubyBaseAtLineStart = SpreadRubyBaseAtLineStart ?? lower?.SpreadRubyBaseAtLineStart,
            EmphasisSide = EmphasisSide ?? lower?.EmphasisSide,
            EmphasisMarkSizeEm = EmphasisMarkSizeEm ?? lower?.EmphasisMarkSizeEm,
            Baseline = Baseline ?? lower?.Baseline,
        };
}

/// <summary>Which page band a layout region belongs to.</summary>
public enum RegionKind
{
    /// <summary>Main page body.</summary>
    Body,

    /// <summary>Page header band, above the body.</summary>
    Header,

    /// <summary>Page footer band, below the body.</summary>
    Footer,
}

/// <summary>
/// Separator rule drawn by a header or footer band, usually at the band's body-facing edge.
/// </summary>
public sealed class PageSeparatorStyle
{
    /// <summary>Whether the rule is drawn.</summary>
    public bool Enabled { get; init; }

    /// <summary>Rule thickness in pixels.</summary>
    public float Thickness { get; init; } = 1f;

    /// <summary>Rule colour.</summary>
    public Godot.Color Color { get; init; } = new(0.75f, 0.78f, 0.82f);

    /// <summary>Distance from the band's body-facing edge, in pixels.</summary>
    public float Offset { get; init; }
}

/// <summary>What happens when a header/footer band's content exceeds its extent.</summary>
public enum PageBandOverflow
{
    /// <summary>Drop lines that fall outside the band; the body keeps its reserved space.</summary>
    Clip,

    /// <summary>Keep every line, even when it overlaps the body.</summary>
    Overflow,
}

/// <summary>
/// A page header or footer: a region with its own writing mode and paragraph content, plus an optional separator
/// rule. It spans the page width and is not part of the body's column slots.
/// </summary>
public sealed class PageBandStyle
{
    /// <summary>Extent of the band along the page's block axis, in pixels.</summary>
    public float Extent { get; init; }

    /// <summary>Inset between the band's edges and its content, in pixels.</summary>
    public float Padding { get; init; }

    /// <summary>Clear space between this band and the page body, in pixels.</summary>
    public float Gap { get; init; }

    /// <summary>How content beyond <see cref="Extent"/> is treated.</summary>
    public PageBandOverflow Overflow { get; init; } = PageBandOverflow.Clip;

    /// <summary>Writing mode used inside the band.</summary>
    public WritingMode WritingMode { get; init; } = WritingMode.HorizontalTb;

    /// <summary>Paragraphs shown in the band.</summary>
    public System.Collections.Generic.List<ParagraphLayout> Paragraphs { get; } = [];

    /// <summary>Optional separator rule at the band's body-facing edge.</summary>
    public PageSeparatorStyle? Separator { get; init; }
}

/// <summary>
/// How a page body is divided into region slots. A column slot is a region, not a container of regions.
/// </summary>
public sealed class ColumnStyle
{
    /// <summary>Number of equal columns; 1 is a single-column page.</summary>
    public int Count { get; init; } = 1;

    /// <summary>Column width in pixels for one column, or null for equal division of the page width.</summary>
    public float? Width { get; init; }

    /// <summary>Gap between columns in pixels.</summary>
    public float Gap { get; init; }

    /// <summary>Whether to draw a rule in each gap.</summary>
    public bool Rule { get; init; }
}

/// <summary>Per-edge page margins. An edge left at 0 falls back to <see cref="PageStyle.Padding"/>.</summary>
public sealed class PageMargins
{
    /// <summary>Top margin in pixels.</summary>
    public float Top { get; init; }

    /// <summary>Right margin in pixels.</summary>
    public float Right { get; init; }

    /// <summary>Bottom margin in pixels.</summary>
    public float Bottom { get; init; }

    /// <summary>Left margin in pixels.</summary>
    public float Left { get; init; }
}

/// <summary>Physical page template: size, margins, progression and columns.</summary>
public sealed class PageStyle
{
    /// <summary>Page width and height in pixels.</summary>
    public Godot.Vector2 Size { get; init; }

    /// <summary>Uniform page margin in pixels; used where <see cref="Margins"/> does not set an edge.</summary>
    public float Padding { get; init; }

    /// <summary>Optional per-edge margins; null falls back to <see cref="Padding"/>.</summary>
    public PageMargins? Margins { get; init; }

    /// <summary>
    /// Minimum clear distance kept before a page edge or band when an unbreakable line has to overflow its body
    /// slot. The overflow budget never consumes this last gap; default 8 px.
    /// </summary>
    public float MinimumGap { get; init; } = 8f;

    /// <summary>Page progression used for recto/verso resolution.</summary>
    public PageProgression Progression { get; init; } = PageProgression.LeftToRight;

    /// <summary>Number of the first page; 1 is the usual first page.</summary>
    public int FirstPageNumber { get; init; } = 1;

    /// <summary>Column definition for the page body.</summary>
    public ColumnStyle Columns { get; init; } = new();

    /// <summary>Header band and its optional separator, or null when the page has no header.</summary>
    public PageBandStyle? Header { get; init; }

    /// <summary>Footer band and its optional separator, or null when the page has no footer.</summary>
    public PageBandStyle? Footer { get; init; }
}

/// <summary>Page progression direction.</summary>
public enum PageProgression
{
    /// <summary>Pages advance left to right.</summary>
    LeftToRight,

    /// <summary>Pages advance right to left.</summary>
    RightToLeft,
}

/// <summary>Whether pages are filled to their bottom edge or may end early.</summary>
public enum PageFillPolicy
{
    /// <summary>Fill the page by stretching allowed spacing where possible.</summary>
    Flush,

    /// <summary>Allow the last line to end before the page's bottom edge.</summary>
    Ragged,
}

/// <summary>How a region grows when its content is laid out.</summary>
public enum RegionExpansion
{
    /// <summary>Grow along the inline axis, leaving the block extent fixed (ordinary vertical writing).</summary>
    GrowInline,

    /// <summary>Paginate when the inline limit is reached instead of growing without bound.</summary>
    Paginate,

    /// <summary>Keep the requested fixed extent and clip or overflow per policy.</summary>
    Fixed,
}

/// <summary>What a region may do at a page or column boundary.</summary>
public enum RegionBreakPolicy
{
    /// <summary>Break where the flow requires it.</summary>
    Auto,

    /// <summary>Keep the region on one page or column when possible.</summary>
    Avoid,

    /// <summary>Begin the region on a new page.</summary>
    ForcePage,

    /// <summary>Begin the region in a new column.</summary>
    ForceColumn,
}

/// <summary>A paragraph inside a region: its settings and its semantic elements.</summary>
public sealed class ParagraphLayout
{
    /// <summary>Paragraph-level overrides, or null for the region/document defaults.</summary>
    public ParagraphSettings? Settings { get; init; }

    /// <summary>Semantic elements in this paragraph, in reading order.</summary>
    public System.Collections.Generic.List<DrawElement> Elements { get; } = [];

    /// <summary>Stable heading identifier, or null when this paragraph is not a heading.</summary>
    public string? HeadingId { get; init; }

    /// <summary>Heading level (1 = top-level), or null when this paragraph is not a heading.</summary>
    public int? HeadingLevel { get; init; }

    /// <summary>Heading text override, or null to take it from the paragraph's text elements.</summary>
    public string? HeadingText { get; init; }
}

/// <summary>
/// The basic layout region: its own writing mode, extent rules and paragraph stream. Pages and columns split and
/// organize regions; a region does not contain columns.
/// </summary>
public sealed class RegionLayout
{
    /// <summary>Writing mode used inside this region; independent of the page and column.</summary>
    public WritingMode WritingMode { get; init; } = WritingMode.HorizontalTb;

    /// <summary>Extent across the reading direction, in pixels (column width for vertical writing).</summary>
    public float BlockExtent { get; init; }

    /// <summary>Default space after each paragraph in this region, in pixels.</summary>
    public float ParagraphSpacing { get; init; }

    /// <summary>Extra line spacing in pixels for this region; 0 uses the request default.</summary>
    public float LineSpacing { get; init; }

    /// <summary>Minimum line height in pixels for this region; 0 uses the font's own line height.</summary>
    public float LineHeight { get; init; }

    /// <summary>Baseline policy for this region, or null for the language profile's default.</summary>
    public BaselineKind? Baseline { get; init; }

    /// <summary>Explicit pagination choice for this region, or null to infer it from its extents.</summary>
    public bool? Paginate { get; init; }

    /// <summary>Maximum extent along the reading direction, or null for unbounded growth.</summary>
    public float? InlineLimit { get; init; }

    /// <summary>How this region grows or paginates.</summary>
    public RegionExpansion Expansion { get; init; } = RegionExpansion.GrowInline;

    /// <summary>What the region may do at a page or column boundary.</summary>
    public RegionBreakPolicy BreakPolicy { get; init; } = RegionBreakPolicy.Auto;

    /// <summary>Internal padding for this region.</summary>
    public float Padding { get; init; }

    /// <summary>Soft rules requested for this region, or null for the document defaults.</summary>
    public TypographyRequirements? Requirements { get; init; }

    /// <summary>Paragraphs in reading order.</summary>
    public System.Collections.Generic.List<ParagraphLayout> Paragraphs { get; } = [];
}

/// <summary>
/// New document model: an ordered list of basic regions plus the page template that organizes them.
/// <para>
/// A region owns its writing mode, extents and paragraphs. Pages and columns are ways of splitting and organizing
/// those regions, not parents of them; a page body is a region, and a columned body is one region per slot.
/// </para>
/// </summary>
/// <summary>How a document uses its page extent: fixed pages, or one growing flow.</summary>
public enum TypographyDocumentMode
{
    /// <summary>Pages have fixed bounds; content is broken across pages along the inline direction.</summary>
    Paged,

    /// <summary>No page sequence; content grows along the inline direction and one synthesized page reports the extent.</summary>
    Flow,
}

/// <summary>The direction in which a flow document's extent grows without a page bound.</summary>
public enum FlowDirection
{
    /// <summary>Content extends sideways; this matches vertical writing.</summary>
    Horizontal,

    /// <summary>Content extends downward; this matches horizontal writing.</summary>
    Vertical,
}

public sealed class TypographyDocument
{
    /// <summary>
    /// Document layout mode. <see cref="TypographyDocumentMode.Paged"/> keeps page bounds finite and breaks content
    /// across pages; <see cref="TypographyDocumentMode.Flow"/> grows along the inline direction (horizontal
    /// writing grows vertically, vertical writing grows horizontally) and returns one synthesized page.
    /// </summary>
    public TypographyDocumentMode Mode { get; init; } = TypographyDocumentMode.Paged;

    /// <summary>
    /// The unbounded axis of a <see cref="TypographyDocumentMode.Flow"/> document. Regions keep their own writing
    /// modes: a region whose block axis follows this direction may continue along it when its cross extent is
    /// declared; a differently oriented region must declare both <see cref="RegionLayout.BlockExtent"/> and
    /// <see cref="RegionLayout.InlineLimit"/> and remains a finite block. Null defaults to
    /// <see cref="FlowDirection.Vertical"/>.
    /// </summary>
    public FlowDirection? FlowDirection { get; init; }

    /// <summary>Language used when a region or paragraph states none.</summary>
    public string? LanguageTag { get; init; }

    /// <summary>Page template.</summary>
    public PageStyle Page { get; init; } = new();

    /// <summary>Document-level soft requirements, or null for the language defaults.</summary>
    public TypographyRequirements? Requirements { get; init; }

    /// <summary>Flow regions in document order, when the document is not split into higher-level sections.</summary>
    public System.Collections.Generic.List<RegionLayout> Regions { get; } = [];

    /// <summary>Higher-level sections in document order; their regions carry the content.</summary>
    public System.Collections.Generic.List<DocumentSection> Sections { get; } = [];

    /// <summary>Document-level header/footer policy, or null.</summary>
    public PageFurniturePolicy? Furniture { get; init; }

    /// <summary>Default page-numbering policy, or null when sections supply their own.</summary>
    public PageNumberingStyle? Numbering { get; init; }
}
