using System;
using System.Collections.Generic;
using GodotNodeExtension.Component.Typography.Core.Fonts;
using GodotNodeExtension.Component.Typography.Core.Hyphenation;
using GodotNodeExtension.Component.Typography.Core.Model;
using GodotNodeExtension.Component.Typography.Core.Unicode;
using GodotNodeExtension.Component.Typography.Languages;
using SkiaSharp;

namespace GodotNodeExtension.Component.Typography.Core;

/// <summary>
/// Orchestrates the Prepare phase (P1→P2→P3) of the typography pipeline.
/// Converts DrawElement sequences into measured <see cref="PreparedContent"/> ready for layout.
///
/// Pipeline steps:
///   P1: Segmentation (via <see cref="Segmenter"/>)
///   P2: Character classification (done inline during P1)
///   P3: HarfBuzz shaping and measurement (via <see cref="HarfBuzzTextShaper"/>)
///
/// Thread-safe for single-writer usage on the typography server thread.
/// </summary>
public class ContentPreparer : IDisposable
{
    private readonly Segmenter _segmenter = new();
    private readonly Dictionary<ShaperKey, HarfBuzzTextShaper> _shaperCache = [];
    private readonly SKFontManager _fontManager;

    /// <summary>
    /// Effective typography per language tag, resolved once per tag. The compile phase asks per segment, and
    /// the answer depends only on the tag and the request, so resolving it per segment would be repeated work
    /// with an identical result.
    /// </summary>
    private readonly Dictionary<string, ResolvedTypography> _typographyCache = new(StringComparer.OrdinalIgnoreCase);

    private TypographySettings _requestSettings = new();
    private bool _disposed;

    /// <summary>
    /// Create a ContentPreparer with the default system font manager.
    /// </summary>
    public ContentPreparer() : this(SKFontManager.Default)
    {
    }

    /// <summary>
    /// Create a ContentPreparer with a specific font manager for fallback resolution.
    /// </summary>
    /// <param name="fontManager">Font manager for fallback typeface lookup.</param>
    public ContentPreparer(SKFontManager fontManager)
    {
        _fontManager = fontManager ?? throw new ArgumentNullException(nameof(fontManager));
    }

    /// <summary>
    /// Prepare a complete set of DrawElements into measured content.
    /// Runs P1 (segmentation), P2 (classification), and P3 (HarfBuzz measurement).
    /// </summary>
    /// <param name="elements">Source DrawElements to prepare.</param>
    /// <param name="request">
    /// The layout request whose language and overrides govern this content. It matters here, and not only
    /// during layout, because shaping is the first stage a language changes anything in: a paragraph that
    /// declares English must be shaped as English, not as whatever the document's other paragraphs are.
    /// </param>
    /// <returns>A <see cref="PreparedContent"/> with all segments measured and ready for layout.</returns>
    public PreparedContent Prepare(ReadOnlySpan<DrawElement> elements, TypographySettings? request = null)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        UseRequest(request);
        _bidiLevels.Clear();
        _paragraphBaseLevel.Clear();

        // P1 + P2: Segment and classify
        _segmenter.Reset();
        var segments = _segmenter.Segment(elements);
        _segmentList = segments;

        // Display forms come before measurement: they decide the text the shaper gets. Mirroring runs first: it
        // answers what the character looks like in a right-to-left run, and a language's own form for a quotation
        // mark then has the last word over it.
        ApplyMirroring(segments, 0, segments.Count);
        ApplyLetterforms(segments, 0, segments.Count);

        // Word hyphenation last among the text-level passes: it needs the paragraph language (which the stamping
        // before this established) and it cuts segments, so anything that reads them should run before it.
        ApplyHyphenation(segments, 0, segments.Count);

        // P3: Measure each segment via HarfBuzz
        MeasureSegments(segments);

        // Build result. The axes come from the same resolution the stages use, so the mode cannot be read two
        // different ways.
        var result = new PreparedContent(segments, [], elements.Length) { Axes = AxesFor(TypographyFor(null)) };
        result.BuildParagraphs();
        MeasureRubies(result, segments, 0, segments.Count);

        // The gaps between neighbouring annotations first, then the grid: both widen the base, and the grid reads the
        // room the annotations took so that the characters that carry a reading are not given a second space
        // (clreq §5.5.3.2's note).
        ApplyAnnotationGaps(result, segments, 0, segments.Count);
        ApplyAnnotationGrid(result, segments, 0, segments.Count);
        return result;
    }

    /// <summary>
    /// Incrementally prepare a single DrawElement and append to existing content.
    /// Used for streaming/progressive builds.
    /// </summary>
    /// <param name="content">Existing prepared content to append to.</param>
    /// <param name="element">The new element to prepare.</param>
    /// <param name="sourceIndex">Index of this element in the source list.</param>
    /// <param name="request">The layout request whose language and overrides govern this content.</param>
    public void AppendPrepare(
        PreparedContent content,
        ref DrawElement element,
        int sourceIndex,
        TypographySettings? request = null)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        UseRequest(request);

        int segmentsBefore = content.Segments.Count;

        // P1 + P2: Segment the new element
        _segmenter.SegmentSingle(ref element, sourceIndex, content.Segments);

        _segmentList = content.Segments;

        // The new segments need the language of their paragraph before they can be measured.
        Segmenter.StampParagraphLanguages(content.Segments, segmentsBefore);

        // Display forms come before measurement: they decide the text the shaper gets.
        ApplyMirroring(content.Segments, segmentsBefore, content.Segments.Count);
        ApplyLetterforms(content.Segments, segmentsBefore, content.Segments.Count);
        ApplyHyphenation(content.Segments, segmentsBefore, content.Segments.Count);

        // P3: Measure only the newly added segments
        MeasureSegmentsRange(content.Segments, segmentsBefore, content.Segments.Count);

        content.SourceCount = sourceIndex + 1;

        // Rebuild paragraphs (could be optimized to only update the tail)
        content.BuildParagraphs();
        MeasureRubies(content, content.Segments, segmentsBefore, content.Segments.Count);
        ApplyAnnotationGaps(content, content.Segments, segmentsBefore, content.Segments.Count);
        ApplyAnnotationGrid(content, content.Segments, segmentsBefore, content.Segments.Count);
    }

    /// <summary>
    /// Bidi levels per source element, computed on demand for the elements whose text is not purely left to right.
    /// <para>
    /// Keyed by source element because that is the unit the algorithm resolves: one pass per element covers every
    /// segment it was cut into, and a document with nothing right-to-left in it never fills this at all.
    /// </para>
    /// </summary>
    private readonly Dictionary<int, byte[]> _bidiLevels = [];

    /// <summary>Base level per paragraph, decided once from the paragraph's own text (rules P2 and P3).</summary>
    private readonly Dictionary<int, int> _paragraphBaseLevel = [];

    /// <summary>
    /// The segments of the content being prepared, so a paragraph's text can be rebuilt from them when its base
    /// direction has to be decided.
    /// </summary>
    private List<TextSegment>? _segmentList;

    /// <summary>
    /// The direction a segment is shaped in: its own run's, not the paragraph's.
    /// <para>
    /// This is the piece that makes mixed text come out right. A right-to-left paragraph that quotes a Latin word
    /// shapes that word left to right — otherwise its glyphs come out reversed — and a left-to-right document pays
    /// nothing for the question because it is answered by a single call that finds nothing right to left in it.
    /// </para>
    /// </summary>
    /// <param name="segment">Segment about to be shaped.</param>
    /// <returns>The direction the run is written in.</returns>
    private TextDirection DirectionOfSegment(in TextSegment segment)
    {
        ResolvedTypography typography = TypographyFor(segment.LanguageTag);

        if (typography.Direction != TextDirection.RightToLeft
            && !BidiResolver.HasRightToLeft(segment.Source.Text ?? string.Empty))
        {
            return typography.Direction;
        }

        byte[] levels = LevelsOfSource(segment);

        if (levels.Length == 0)
            return typography.Direction;

        int index = Math.Clamp(segment.CharOffset, 0, levels.Length - 1);
        return (levels[index] & 1) == 1 ? TextDirection.RightToLeft : TextDirection.LeftToRight;
    }

    /// <summary>
    /// Adopt the request the following segments are prepared with. A different request invalidates the
    /// per-language resolutions, which were computed with the previous one.
    /// </summary>
    /// <param name="request">The new request, or null to keep the current one.</param>
    private void UseRequest(TypographySettings? request)
    {
        if (request is null || ReferenceEquals(request, _requestSettings))
            return;

        _requestSettings = request;
        _typographyCache.Clear();
    }

    /// <summary>
    /// Orientation the layout of a request happens in: the writing mode its typography resolved to (the request's
    /// override, or the language's), and the content box' extent along the block axis.
    /// </summary>
    /// <param name="typography">The request's effective typography.</param>
    /// <returns>The axes the layout stages read.</returns>
    private static LayoutAxes AxesFor(ResolvedTypography typography) =>
        new(typography.WritingMode, typography.MaxWidth);

    /// <summary>
    /// Effective typography for one paragraph language, as the compile phase needs it (a segment knows its
    /// paragraph's language tag but not the settings object behind it).
    /// </summary>
    /// <param name="languageTag">Language of the segment's paragraph, or null when it declares none.</param>
    /// <returns>The merged parameters for that language.</returns>
    private ResolvedTypography TypographyFor(string? languageTag)
    {
        string key = languageTag ?? string.Empty;

        if (_typographyCache.TryGetValue(key, out ResolvedTypography? cached))
            return cached;

        ResolvedTypography resolved = LanguageProfileRegistry.Shared.Resolve(_requestSettings, languageTag);
        _typographyCache[key] = resolved;
        return resolved;
    }

    /// <summary>
    /// Cut words at the positions their language allows a break, so the line breaker can break inside a word instead
    /// of dropping the whole of it to the next line.
    /// <para>
    /// The cut happens here rather than in the segmenter because it needs the paragraph's language, which the
    /// segmenter does not know yet; a segment becomes as many segments as the word has break opportunities, which is
    /// the same shape the Unicode algorithm produces for punctuation and hyphens. A language without patterns (or a
    /// request that switched hyphenation off) leaves every segment as it was.
    /// </para>
    /// </summary>
    /// <param name="segments">Segment list to cut in place.</param>
    /// <param name="from">First segment to consider, inclusive.</param>
    /// <param name="to">One past the last segment to consider.</param>
    private void ApplyHyphenation(List<TextSegment> segments, int from, int to)
    {
        var positions = new List<int>();

        for (int i = from; i < to && i < segments.Count; i++)
        {
            TextSegment segment = segments[i];

            // Only a run of letters is a word: a run that already carries digits, a hyphen or a slash has its break
            // opportunities from the Unicode algorithm, and adding more there would move its pieces around.
            if (segment.CharClass != CharacterClass.Latin || segment.CharLength < 4
                || segment.DisplayText is not null || !IsWordOfLetters(segment.Text))
            {
                continue;
            }

            ResolvedTypography typography = TypographyFor(segment.LanguageTag);

            if (!typography.EnableHyphenation || typography.Hyphenation is not { } patterns)
                continue;

            positions.Clear();
            Hyphenator.Opportunities(segment.Text, patterns, positions);

            if (positions.Count == 0)
                continue;

            // The hyphen is shaped here, once per word: only the pieces that could end a line reserve it, and a piece
            // whose word continues on the next line has to fit the hyphen as well.
            SplitAt(segments, i, segment, positions, ShapeHyphen(segment));
            to += positions.Count;
        }
    }

    /// <summary>Whether every character of the text is a letter, which is what makes it a word to hyphenate.</summary>
    /// <param name="text">Text of the segment.</param>
    /// <returns>True when the text is letters only.</returns>
    private static bool IsWordOfLetters(string text)
    {
        foreach (char character in text)
        {
            if (!char.IsLetter(character))
                return false;
        }

        return true;
    }

    /// <summary>
    /// Shape the hyphen a cut word may end a line with, in the font and size that word is set in. Null when the font
    /// cannot be resolved, in which case the pieces simply do not reserve one.
    /// </summary>
    /// <param name="segment">A piece of the word being cut.</param>
    /// <returns>The shaped hyphen, or null.</returns>
    private GlyphRun? ShapeHyphen(in TextSegment segment)
    {
        if (segment.Source.Font is null
            || !TryResolveTypeface(segment, out SKTypeface? typeface, out ulong fontId) || typeface is null)
        {
            return null;
        }

        float fontSize = segment.Source.FontSize > 0 ? segment.Source.FontSize : 16f;
        ResolvedTypography hyphenTypography = TypographyFor(segment.LanguageTag);
        var options = new ShapingOptions
        {
            Language = hyphenTypography.OpenTypeLanguageTag,
            Direction = TextDirection.LeftToRight,
            IsVertical = hyphenTypography.WritingMode != WritingMode.HorizontalTb,
        };

        HarfBuzzTextShaper shaper = GetOrCreateShaper(typeface, fontSize, options);
        Glyph[] glyphs = shaper.ShapeGlyphs("-", fontId, _fontManager);
        float width = 0f;

        foreach (Glyph glyph in glyphs)
            width += glyph.Advance;

        return new GlyphRun
        {
            FontId = fontId,
            FontSize = fontSize,
            Glyphs = glyphs,
            Origin = Godot.Vector2.Zero,
            Width = width,
        };
    }

    /// <summary>
    /// Resolve the typeface and catalog id a segment is drawn with, the way <see cref="MeasureTextSegment"/> does.
    /// </summary>
    /// <param name="segment">Segment to resolve for.</param>
    /// <param name="typeface">Receives the typeface, or null.</param>
    /// <param name="fontId">Receives the catalog id.</param>
    /// <returns>True when both were resolved.</returns>
    private static bool TryResolveTypeface(in TextSegment segment, out SKTypeface? typeface, out ulong fontId)
    {
        typeface = null;
        fontId = segment.Source.ResolvedFontId;

        if (fontId == 0 && segment.Source.Font is not null)
            fontId = FontCatalog.Shared.Resolve(segment.Source.Font);

        return fontId != 0 && FontCatalog.Shared.TryGetTypeface(fontId, out typeface) && typeface is not null;
    }

    /// <summary>
    /// Replace one segment with the pieces its break positions define, carrying the source offsets over so selection
    /// and hit testing still map back to what the caller wrote, and giving every piece that could end a line the
    /// hyphen it would end it with.
    /// </summary>
    /// <param name="segments">Segment list to modify.</param>
    /// <param name="index">Index of the segment being cut.</param>
    /// <param name="segment">The segment itself.</param>
    /// <param name="positions">Break positions inside the word, ascending.</param>
    /// <param name="hyphen">The shaped hyphen, or null when it could not be shaped.</param>
    private static void SplitAt(
        List<TextSegment> segments,
        int index,
        in TextSegment segment,
        List<int> positions,
        GlyphRun? hyphen)
    {
        var pieces = new List<TextSegment>(positions.Count + 1);
        int start = 0;

        foreach (int position in positions)
        {
            var piece = Piece(segment, start, position);
            piece.HyphenRun = hyphen;
            pieces.Add(piece);
            start = position;
        }

        pieces.Add(Piece(segment, start, segment.Text.Length));
        segments.RemoveAt(index);
        segments.InsertRange(index, pieces);
    }

    /// <summary>One piece of a cut word, with its source range shifted to the piece.</summary>
    /// <param name="segment">The word being cut.</param>
    /// <param name="start">First character of the piece.</param>
    /// <param name="end">One past its last character.</param>
    /// <returns>The piece, ready to be measured.</returns>
    private static TextSegment Piece(in TextSegment segment, int start, int end) => segment with
    {
        CharOffset = segment.CharOffset + start,
        CharLength = end - start,
        Text = segment.Text[start..end],
        CanBreakAfter = true,
        Width = 0f,
        MinWidth = 0f,
        GlyphAdvances = null,
        Glyphs = null,
        HyphenRun = null,
    };

    /// <summary>
    /// Replace the characters a right-to-left run draws as their mirror image (UAX #9, rule L4): a bracket, a
    /// quotation mark, an angle bracket.
    /// <para>
    /// The rule is per character and not per run: a character is mirrored when its own resolved level is odd, which
    /// is the level the algorithm reported for it. The substitution writes <see cref="TextSegment.DisplayText"/>,
    /// the same channel the language-specific forms use, so the source text, its ranges and the character class all
    /// stay what the caller wrote.
    /// </para>
    /// </summary>
    /// <param name="segments">Segment list to rewrite in place.</param>
    /// <param name="from">First segment to consider, inclusive.</param>
    /// <param name="to">One past the last segment to consider.</param>
    private void ApplyMirroring(List<TextSegment> segments, int from, int to)
    {
        for (int i = from; i < to; i++)
        {
            var segment = segments[i];

            if (segment.CharLength == 0 || string.IsNullOrEmpty(segment.Text))
                continue;

            byte[] levels = LevelsOfSource(segment);

            if (levels.Length == 0)
                continue;

            char[]? mirrored = null;

            for (int c = 0; c < segment.Text.Length; c++)
            {
                int index = Math.Clamp(segment.CharOffset + c, 0, levels.Length - 1);

                if ((levels[index] & 1) == 0)
                    continue;

                int codePoint = segment.Text[c];
                int replacement = BidiMirroringData.Mirror(codePoint);

                if (replacement == codePoint || replacement > char.MaxValue)
                    continue;

                mirrored ??= segment.Text.ToCharArray();
                mirrored[c] = (char)replacement;
            }

            if (mirrored is null)
                continue;

            segment.DisplayText = new string(mirrored);
            segments[i] = segment;
        }
    }

    /// <summary>
    /// The resolved levels of a segment's source text, computed once per source element and only when the text has
    /// something right to left in it; an empty array means the question does not arise.
    /// </summary>
    /// <param name="segment">Segment whose levels are wanted.</param>
    /// <returns>One level per code unit of the source element's text, or an empty array.</returns>
    private byte[] LevelsOfSource(in TextSegment segment)
    {
        string text = segment.Source.Text ?? string.Empty;

        if (text.Length == 0)
            return [];

        ResolvedTypography typography = TypographyFor(segment.LanguageTag);

        if (typography.Direction != TextDirection.RightToLeft && !BidiResolver.HasRightToLeft(text))
            return [];

        if (_bidiLevels.TryGetValue(segment.SourceIndex, out byte[]? levels))
            return levels;

        // The base direction belongs to the paragraph, not to the element: an element that carries no strong
        // character at all (a number, a punctuation mark) has no opinion, and asking it on its own would give the
        // digits of a right-to-left paragraph a left-to-right base.
        levels = BidiResolver.LevelsOf(text, BaseLevelOf(segment));
        _bidiLevels[segment.SourceIndex] = levels;
        return levels;
    }

    /// <summary>
    /// The base level in force for a segment: the paragraph's own, decided from the paragraph's text when the
    /// language does not simply say "right to left".
    /// </summary>
    /// <param name="segment">Segment whose paragraph is being resolved.</param>
    /// <returns>0 for a left-to-right paragraph, 1 for a right-to-left one.</returns>
    private int BaseLevelOf(in TextSegment segment)
    {
        if (TypographyFor(segment.LanguageTag).Direction == TextDirection.RightToLeft)
            return 1;

        if (_paragraphBaseLevel.TryGetValue(segment.ParagraphIndex, out int cached))
            return cached;

        string paragraph = ParagraphTextOf(segment.ParagraphIndex);
        int level = paragraph.Length == 0
            ? 0
            : BidiAlgorithm.ParagraphLevel(CodePointsOf(paragraph), BidiAlgorithm.Auto);

        _paragraphBaseLevel[segment.ParagraphIndex] = level;
        return level;
    }

    /// <summary>The text of one paragraph, rebuilt from the segments that belong to it.</summary>
    /// <param name="paragraphIndex">Paragraph to rebuild.</param>
    /// <returns>The paragraph's text, in logical order.</returns>
    private string ParagraphTextOf(int paragraphIndex)
    {
        if (_segmentList is not { } segments)
            return string.Empty;

        var text = new System.Text.StringBuilder();

        foreach (TextSegment segment in segments)
        {
            if (segment.ParagraphIndex == paragraphIndex && segment.CharLength > 0)
                text.Append(segment.Text);
        }

        return text.ToString();
    }

    /// <summary>The code points of a string, for the rules that work on code points rather than characters.</summary>
    /// <param name="text">Text to convert.</param>
    /// <returns>One code point per element.</returns>
    private static int[] CodePointsOf(string text)
    {
        var points = new List<int>(text.Length);

        for (int i = 0; i < text.Length; i++)
        {
            if (char.IsHighSurrogate(text[i]) && i + 1 < text.Length && char.IsLowSurrogate(text[i + 1]))
            {
                points.Add(char.ConvertToUtf32(text[i], text[i + 1]));
                i++;
            }
            else
            {
                points.Add(text[i]);
            }
        }

        return [.. points];
    }

    /// <summary>
    /// Apply the display forms of each segment's language, before anything is measured: the form decides the
    /// width, so it has to be chosen while the layout is still width-independent.
    /// </summary>
    /// <param name="segments">Segment list to rewrite in place.</param>
    /// <param name="from">First segment to consider, inclusive.</param>
    /// <param name="to">One past the last segment to consider.</param>
    private void ApplyLetterforms(List<TextSegment> segments, int from, int to)
    {
        for (int i = from; i < to; i++)
        {
            var segment = segments[i];

            if (string.IsNullOrEmpty(segment.Text))
                continue;

            ResolvedTypography typography = TypographyFor(segment.LanguageTag);

            if (!typography.EnableLetterformSubstitution)
                continue;

            string? display = LetterformResolver.Substitute(
                segment.DisplayText ?? segment.Text, segment.CharClass, typography.Letterforms,
                typography.WritingMode);

            if (display is null)
                continue;

            segment.DisplayText = display;
            segments[i] = segment;
        }
    }

    /// <summary>
    /// Whether an annotation is written in Latin letters. Pinyin tone marks are Latin Extended letters, so they
    /// count; kana and Bopomofo do not.
    /// </summary>
    /// <param name="text">Annotation text.</param>
    /// <returns>True when its first significant character is a Latin letter.</returns>
    private static bool IsRomanized(string text)
    {
        foreach (char c in text)
        {
            if (char.IsWhiteSpace(c))
                continue;

            return c is (>= '\u0041' and <= '\u005A')
                or (>= '\u0061' and <= '\u007A')
                or (>= '\u00C0' and <= '\u024F');
        }

        return false;
    }

    /// <summary>
    /// Measure the annotations the source elements of the given range carry, and mark the cluster positions a
    /// break may not split.
    /// <para>
    /// This belongs to the compile phase for the same reason the base text does: an annotation has a width and a
    /// height and both are independent of the line width, so a resize must reuse them. Where an annotation ends
    /// up is decided during line assembly, because that is where the base text is positioned.
    /// </para>
    /// </summary>
    /// <param name="content">Content the annotations are recorded on.</param>
    /// <param name="segments">The prepared segments.</param>
    /// <param name="from">First segment of the range that gained annotations.</param>
    /// <param name="to">One past the last segment of that range.</param>
    /// <exception cref="NotSupportedException">When an annotation asks for a distribution the engine lacks.</exception>
    private void MeasureRubies(PreparedContent content, List<TextSegment> segments, int from, int to)
    {
        var sources = new List<int>();

        for (int i = from; i < to; i++)
        {
            TextSegment segment = segments[i];

            if (segment.Source.Ruby is null || segment.Source.Font is null || segment.CharLength == 0)
                continue;

            if (sources.Count == 0 || sources[^1] != segment.SourceIndex)
                sources.Add(segment.SourceIndex);
        }

        foreach (int sourceIndex in sources)
        {
            var clusters = new List<int>();

            for (int i = from; i < to; i++)
            {
                if (segments[i].SourceIndex == sourceIndex && segments[i].CharLength > 0)
                    clusters.Add(i);
            }

            if (clusters.Count == 0)
                continue;

            TextSegment first = segments[clusters[0]];
            RubySpec spec = first.Source.Ruby!;

            ulong fontId = first.Source.ResolvedFontId;
            if (fontId == 0)
                fontId = FontCatalog.Shared.Resolve(first.Source.Font!);

            if (!FontCatalog.Shared.TryGetTypeface(fontId, out SKTypeface? typeface) || typeface is null)
                continue;

            float baseSize = first.Source.FontSize > 0 ? first.Source.FontSize : DefaultRubyBaseSize;

            float rubySize = baseSize * (spec.SizeRatio > 0f ? spec.SizeRatio : 0.5f);
            ResolvedTypography annotationTypography = TypographyFor(first.LanguageTag);
            RubyPlacement placement = annotationTypography.RubyPlacement;

            // A Romanized annotation is a horizontal text run even when it is the forced-vertical exception: the
            // layout measures and spaces the whole annotation along a line, and only the finished run is turned.
            // Shaping it vertically would give the glyphs vertical origins and advances, and rotating those again
            // is what made the pinyin overlap and drift out of its band.
            bool romanized = IsRomanized(spec.Text);
            var options = new ShapingOptions
            {
                Language = annotationTypography.OpenTypeLanguageTag,
                Direction = annotationTypography.Direction,

                // How the annotation is shaped follows how it is *set*, not how the document is written: Bopomofo
                // is a column of its own even in horizontal writing (clreq §5.5.3.1), and a vertical layout sets
                // every annotation down its column. Shaping a column along the line leaves each glyph with a
                // horizontal origin and no vertical one, and the renderer then draws every symbol above its own pen
                // - which is what put the whole column up and to the right of where the layout placed it.
                IsVertical = !romanized
                             && (annotationTypography.RubyOrientation == RubyOrientation.Vertical
                                 || annotationTypography.WritingMode != WritingMode.HorizontalTb),
            };

            MeasuredRuby annotation = ShapeAnnotation(spec, rubySize, baseSize, clusters, fontId, typeface, options);

            (float expansion, IReadOnlyList<float> spacing) = annotation.Distribution == RubyDistribution.Jukugo
                ? WidenBaseForAnnotations(annotation, segments, baseSize)
                : (0f, []);

            // An annotation that sits beside its base character takes its room from that character's own advance
            // (clreq §5.5.3.2, note 2), so the base text carries the annotation through the rest of the pipeline:
            // the breaker fits the wider character, the element box includes it and the pen advances over it,
            // none of them knowing that an annotation is why.
            // In vertical writing the side an annotation sits on is the block axis (it goes to the right of the
            // column, clreq §5.5.3.1), so the room cannot come from the base's advance there: the breaker reserves it
            // on the block axis instead, the way it reserves the band above the line in horizontal writing.
            bool verticalLayout = annotationTypography.WritingMode != WritingMode.HorizontalTb;

            // A Romanized annotation is measured as a horizontal run. In a column it must be given enough room
            // along the reading direction, or consecutive readings overlap; that is the forced-vertical exception.
            // Along a line the convention keeps the annotation compact and centred on its base, allowing it to
            // reach over its neighbours (clreq §5.5.4.1); a reading that needs room belongs in Jukugo, which has its
            // own distribution above. Do not turn every long pinyin into extra base spacing.
            if (romanized && verticalLayout && annotation.Distribution != RubyDistribution.Jukugo)
                WidenBaseForRomanization(annotation, segments);

            float sideReserve = placement == RubyPlacement.ReserveBeside && !verticalLayout
                ? WidenBaseBesideAnnotations(annotation, segments, baseSize)
                : 0f;

            annotation = new MeasuredRuby
            {
                Distribution = annotation.Distribution,
                FontSize = annotation.FontSize,
                FontId = annotation.FontId,
                GroupClusterStart = annotation.GroupClusterStart,
                GroupClusterCount = annotation.GroupClusterCount,
                Pieces = annotation.Pieces,
                Ascent = annotation.Ascent,
                Descent = annotation.Descent,
                InkExtent = annotation.InkExtent,
                Expansion = expansion,
                SideReserve = sideReserve,
                SpacingAfterCharacter = spacing,
            };

            content.Rubies[sourceIndex] = annotation;

            // Every position between the first and the last cluster of the run is inside the annotation's group:
            // a break there would separate the annotation from the base text it annotates.
            for (int c = clusters[0] + 1; c <= clusters[^1]; c++)
                content.InsideRubyGroup.Add(c);
        }
    }

    /// <summary>
    /// Give a jukugo run the inter-character spacing its annotations ask for, which is jlreq §F.3's last step: an
    /// annotation wider than the character it belongs to first borrows room from the characters around it - the other
    /// characters of the same compound word, then the kana and punctuation beside it - and only what none of them can
    /// take widens the base text.
    /// <para>
    /// What is handed out is §F.3's total: what the annotations ask for beyond their own characters, less what the
    /// neighbours took. It goes only to the characters whose own reading is longer than two ruby characters (a
    /// reading of one or two fits inside its character at the half size annotations are measured with, which is what
    /// §3.3.7 turns into a rule), in proportion to the length of each of those readings, and each of them is given
    /// half of its share before itself and half after - §F.4's worked example asks for one ruby character of room for
    /// three ruby characters on one base character and states it as a quarter em of the base size on either side.
    /// </para>
    /// <para>
    /// The room is added to the base segments' widths, so it is part of the layout the breaker sees. The cap per gap
    /// is an engine choice: the convention states the principle, not a number, so the limit is recorded here instead
    /// of being implied - and a reading long enough to reach it can still meet its neighbour, which is the one case
    /// where the method does not fit the annotation.
    /// </para>
    /// </summary>
    /// <param name="annotation">The measured jukugo annotation.</param>
    /// <param name="segments">Prepared segments, widened in place.</param>
    /// <param name="baseSize">Base font size in pixels.</param>
    /// <returns>The total room added, in pixels, and the room added after each character of the run.</returns>
    private static (float Total, IReadOnlyList<float> Spacing) WidenBaseForAnnotations(
        MeasuredRuby annotation,
        List<TextSegment> segments,
        float baseSize)
    {
        // One em of the ruby size is the limit §F.1 gives a reading for reaching over a neighbouring character, and
        // §F.3 keeps it; the cap per gap is this engine's own value (see the summary).
        const float maxOverhangEm = 1f;
        const float maxPerGapEm = 0.5f;

        // Two ruby characters at half size occupy exactly one base character, so a reading of one or two is what its
        // character holds by itself; §F.3 expands the spacing for the longer readings only.
        const int longestReadingThatFits = 2;

        IReadOnlyList<RubyPiece> pieces = annotation.Pieces;
        int count = pieces.Count;

        if (count == 0)
            return (0f, []);

        float overhangCap = annotation.FontSize * maxOverhangEm;
        var own = new float[count];
        var demand = new float[count];
        float asked = 0f;

        for (int p = 0; p < count; p++)
        {
            own[p] = CoveredWidthOf(segments, pieces[p]);

            if (pieces[p].Text.Length > longestReadingThatFits)
            {
                demand[p] = MathF.Max(0f, pieces[p].Width - own[p]);
                asked += demand[p];
            }
        }

        if (asked <= 0f)
            return (0f, []);

        // What each gap can take before any of it is handed out: inside the run it is the free half of the
        // neighbouring character's own box (the annotation sitting there leaves that half empty), and at either end
        // of the run it is the neighbouring character itself, when the convention lets a reading reach over it.
        var room = new float[count + 1];

        for (int p = 1; p < count; p++)
            room[p] = MathF.Min(MathF.Max(0f, (own[p] - pieces[p].Width) * 0.5f), overhangCap);

        room[0] = OverhangRoom(segments, pieces[0].ClusterStart - 1, overhangCap);
        room[count] = OverhangRoom(segments, pieces[^1].ClusterStart + pieces[^1].ClusterCount, overhangCap);

        // §F.2's order for what is left: the following character is the first choice, the preceding one comes second.
        float total = 0f;
        float weight = 0f;

        for (int p = 0; p < count; p++)
        {
            if (demand[p] <= 0f)
                continue;

            float after = MathF.Min(demand[p], room[p + 1]);
            room[p + 1] -= after;
            float before = MathF.Min(demand[p] - after, room[p]);
            room[p] -= before;

            total += demand[p] - after - before;
            weight += pieces[p].Text.Length;
        }

        if (total <= 0f)
            return (0f, []);

        float gapCap = baseSize * maxPerGapEm;
        var used = new float[segments.Count];
        float added = 0f;

        for (int p = 0; p < count; p++)
        {
            if (demand[p] <= 0f)
                continue;

            float share = total * pieces[p].Text.Length / weight;
            int first = pieces[p].ClusterStart;
            int last = first + pieces[p].ClusterCount - 1;

            // The gap before a character is carried by the advance of the character in front of it and the gap after
            // it by its own advance, which is what an inter-character space is made of.
            added += AddInterCharacterSpace(segments, used, first - 1, share * 0.5f, gapCap);
            added += AddInterCharacterSpace(segments, used, last, share * 0.5f, gapCap);
        }

        // What each character of the run now carries in the gap after it, indexed from the run's first cluster:
        // the layout reads this back to keep a reading centred on its own character rather than on the box the room
        // beside it widened.
        var spacing = new float[annotation.GroupClusterCount];

        for (int i = 0; i < spacing.Length; i++)
        {
            int cluster = annotation.GroupClusterStart + i;

            if (cluster >= 0 && cluster < used.Length)
                spacing[i] = used[cluster];
        }

        return (added, spacing);
    }

    /// <summary>Width the base clusters of one annotation piece cover, in pixels.</summary>
    /// <param name="segments">The prepared segments.</param>
    /// <param name="piece">Annotation piece to measure against.</param>
    /// <returns>The sum of the widths of the clusters it annotates.</returns>
    private static float CoveredWidthOf(List<TextSegment> segments, in RubyPiece piece)
    {
        float covered = 0f;

        for (int c = piece.ClusterStart; c < piece.ClusterStart + piece.ClusterCount; c++)
        {
            if (c >= 0 && c < segments.Count)
                covered += segments[c].Width;
        }

        return covered;
    }

    /// <summary>
    /// Room the character at a cluster can take of a neighbouring reading: the limit when the convention lets a
    /// reading reach over that character (jlreq §3.3.8), and none when it does not.
    /// <para>
    /// The convention's finer rules - the half em space after a closing bracket, what a line's own adjustment leaves
    /// of it - are not modelled: the room is measured against the one em of the ruby size §F.1 gives every
    /// reach-over, which is the limit §F.3 subtracts with.
    /// </para>
    /// </summary>
    /// <param name="segments">The prepared segments.</param>
    /// <param name="cluster">Cluster of the neighbouring character.</param>
    /// <param name="cap">Limit for one reach-over, in pixels.</param>
    /// <returns>The room that character can take, in pixels.</returns>
    private static float OverhangRoom(List<TextSegment> segments, int cluster, float cap)
    {
        if (cluster < 0 || cluster >= segments.Count)
            return 0f;

        return AllowsAnnotationOverhang(segments[cluster]) ? cap : 0f;
    }

    /// <summary>
    /// Whether a reading may reach over this character (jlreq §3.3.8): not over the ideographic characters, but over
    /// hiragana and katakana - the prolonged sound mark among them - and over the punctuation marks.
    /// </summary>
    /// <param name="segment">Character next to the annotated run.</param>
    /// <returns>True when a reading may reach over it.</returns>
    private static bool AllowsAnnotationOverhang(in TextSegment segment)
    {
        switch (segment.CharClass)
        {
            case CharacterClass.PunctuationOpen:
            case CharacterClass.PunctuationClose:
            case CharacterClass.PunctuationPauseStop:
            case CharacterClass.PunctuationDash:
            case CharacterClass.PunctuationEllipsis:
            case CharacterClass.PunctuationInterpunct:
                return true;

            case CharacterClass.Ideograph:
                // The classifier groups Han, kana and Hangul together, so the script table is what tells the kana -
                // which a reading may reach over - from the ideographic characters, which it may not.
                return !string.IsNullOrEmpty(segment.Text)
                       && (ScriptData.Lookup(segment.Text[0]) is ScriptValue.Hiragana or ScriptValue.Katakana
                           || IsKanaSoundMark(segment.Text[0]));

            default:
                return false;
        }
    }

    /// <summary>
    /// Whether a character is the prolonged sound mark or the kana double hyphen: both are written in the kana block
    /// but carry the Common script, so the script table alone does not count them as kana - and jlreq §3.3.8 names
    /// the prolonged sound mark among the characters a reading may reach over.
    /// </summary>
    /// <param name="c">Character to test.</param>
    /// <returns>True for either mark.</returns>
    private static bool IsKanaSoundMark(char c) => c is '\u30FC' or '\u30A0';

    /// <summary>
    /// Add room to the gap that follows one cluster - that cluster's own advance, which is what an inter-character
    /// space is made of - up to the engine's cap for one gap, and report what was added.
    /// <para>
    /// The room is dropped when the cluster carries no text of its own: a paragraph break, an image or a block's own
    /// boundary has an advance the text does not space, so the gap beside it has nowhere to go.
    /// </para>
    /// </summary>
    /// <param name="segments">The prepared segments, widened in place.</param>
    /// <param name="used">Room already given to each gap, indexed by the cluster that carries it.</param>
    /// <param name="cluster">Cluster whose advance carries the gap.</param>
    /// <param name="amount">Room asked for, in pixels.</param>
    /// <param name="cap">Limit for one gap, in pixels.</param>
    /// <returns>The room actually added, in pixels.</returns>
    private static float AddInterCharacterSpace(
        List<TextSegment> segments,
        float[] used,
        int cluster,
        float amount,
        float cap)
    {
        if (amount <= 0f || cluster < 0 || cluster >= segments.Count)
            return 0f;

        TextSegment target = segments[cluster];

        if (!CarriesInterCharacterSpace(target))
            return 0f;

        float room = cap - used[cluster];

        if (room <= 0f)
            return 0f;

        float added = MathF.Min(amount, room);
        used[cluster] += added;
        target.Width += added;
        segments[cluster] = target;
        return added;
    }

    /// <summary>Whether this cluster's advance is one the text can space.</summary>
    /// <param name="segment">Cluster to test.</param>
    /// <returns>True when an inter-character space can be added after it.</returns>
    private static bool CarriesInterCharacterSpace(in TextSegment segment) => segment.CharClass is not (
        CharacterClass.Break or CharacterClass.Block or CharacterClass.BlockStart or CharacterClass.BlockEnd
        or CharacterClass.NonText or CharacterClass.Tab);

    /// <summary>
    /// Give a Romanized annotation's base characters the room its ink needs along the reading direction. The run
    /// is measured horizontally and only turned later in a column, so its ink can start before the first advance
    /// and end after the last one (a tone mark has no cell of its own); the base characters must grow by the
    /// difference or consecutive readings crowd together.
    /// </summary>
    /// <param name="annotation">Measured Romanized annotation.</param>
    /// <param name="segments">Base segments, widened in place.</param>
    private static void WidenBaseForRomanization(
        MeasuredRuby annotation,
        List<TextSegment> segments)
    {
        foreach (RubyPiece piece in annotation.Pieces)
        {
            if (piece.ClusterCount <= 0)
                continue;

            float own = CoveredWidthOf(segments, piece);
            float inkStart = MathF.Min(0f, piece.InkStart);
            float inkEnd = MathF.Max(piece.Width, piece.InkEnd);
            float demand = (inkEnd - inkStart) - own;

            if (demand <= 0f)
                continue;

            float perCluster = demand / piece.ClusterCount;

            for (int offset = 0; offset < piece.ClusterCount; offset++)
            {
                int cluster = piece.ClusterStart + offset;
                if (cluster < 0 || cluster >= segments.Count)
                    continue;

                TextSegment widened = segments[cluster];
                widened.Width += perCluster;
                segments[cluster] = widened;
            }
        }
    }

    /// <summary>
    /// Give the characters an annotation sits beside the room that annotation needs, and report how much room
    /// that was per character.
    /// <para>
    /// clreq §5.5.3.2 states the room as half of the base character's size; it also says, for a horizontal
    /// paragraph, that every character carries it whether it is annotated or not, which is what keeps such a
    /// paragraph on a grid. This engine adds it only to the characters that are annotated: that is the smallest
    /// implementation of the stated purpose, and the difference is recorded here rather than left implied, so a
    /// later grid pass knows what it would have to add to the rest.
    /// </para>
    /// <para>
    /// The room goes to the last cluster a piece covers, so it lands on the outer side of the annotation rather
    /// than between it and the character before it. It is the same amount for every piece, which is what lets the
    /// assembler recover the advance an annotation was placed against by taking one reserve off the width the
    /// piece covers.
    /// </para>
    /// </summary>
    /// <param name="annotation">The measured annotation.</param>
    /// <param name="segments">Prepared segments, widened in place.</param>
    /// <param name="baseSize">Base font size in pixels.</param>
    /// <returns>The advance added per annotated cluster, in pixels.</returns>
    private static float WidenBaseBesideAnnotations(
        MeasuredRuby annotation,
        List<TextSegment> segments,
        float baseSize)
    {
        // Half the base size is what clreq 5.5.3.2 asks for, and it is also what the column's own ink has to fit
        // in. A Bopomofo tone mark is not a symbol of the reading (clreq 5.5.3.3): it sits against the corner of
        // the last symbol and has no cell of its own, so it reaches past the column - and a room measured with
        // the convention's number alone left that reach sitting on the next character.
        float reserve = MathF.Max(baseSize * TypographyParameters.BesideAnnotationRoomEm, annotation.InkExtent);

        foreach (RubyPiece piece in annotation.Pieces)
        {
            int last = piece.ClusterStart + piece.ClusterCount - 1;

            if (last < 0 || last >= segments.Count)
                continue;

            TextSegment widened = segments[last];
            widened.Width += reserve;
            segments[last] = widened;
        }

        return reserve;
    }

    /// <summary>
    /// Keep a paragraph that carries beside-set annotations on a grid, the way clreq §5.5.3.2's note asks: the spaces
    /// between the base characters, where the annotations sit, hold for the characters that carry none as well -
    /// punctuation marks, Western words and the spaces of a first-line indent included.
    /// <para>
    /// A character that already carries the room its own annotation needed is left alone, so the grid is one space per
    /// character either way; the pass also reaches the rest of the base characters of a group annotation, which the
    /// annotation's own room never covered, and which the convention's "every character" asks for.
    /// </para>
    /// <para>
    /// The pass runs only where the convention asks for it: a paragraph whose language sets its annotations beside the
    /// base text, in horizontal writing - in vertical writing the annotation lives in the line gap instead (the note
    /// under the same clause) - and that carries at least one annotation, since a paragraph with none has no such
    /// space to keep. Everything else is left exactly as measured.
    /// </para>
    /// </summary>
    /// <param name="content">Content the annotations were recorded on.</param>
    /// <param name="segments">The prepared segments.</param>
    /// <param name="from">First segment of the range.</param>
    /// <param name="to">One past the last segment of the range.</param>
    private void ApplyAnnotationGrid(PreparedContent content, List<TextSegment> segments, int from, int to)
    {
        int index = from;

        while (index < to)
        {
            // A paragraph is the run of segments up to its break, which is the unit the convention talks about
            // ("the spaces between the base characters").
            int end = index;

            while (end < to && !IsParagraphBoundary(segments[end].CharClass))
                end++;

            ApplyGridToParagraph(content, segments, index, end);
            index = end + 1;
        }
    }

    /// <summary>Whether a segment of this class ends the run a paragraph is made of.</summary>
    /// <param name="characterClass">Class to test.</param>
    /// <returns>True for the classes that open a new paragraph or block.</returns>
    private static bool IsParagraphBoundary(CharacterClass characterClass) =>
        characterClass is CharacterClass.Break or CharacterClass.Block or CharacterClass.BlockStart
            or CharacterClass.BlockEnd;

    /// <summary>Give the characters of one paragraph the grid space the convention asks for, where it does.</summary>
    /// <param name="content">Content the annotations were recorded on.</param>
    /// <param name="segments">The prepared segments.</param>
    /// <param name="from">First segment of the paragraph.</param>
    /// <param name="to">One past its last segment.</param>
    private void ApplyGridToParagraph(PreparedContent content, List<TextSegment> segments, int from, int to)
    {
        if (to <= from)
            return;

        ResolvedTypography typography = TypographyFor(segments[from].LanguageTag);

        if (typography.AnnotationGridEm <= 0f
            || typography.RubyPlacement != RubyPlacement.ReserveBeside
            || typography.WritingMode != WritingMode.HorizontalTb)
            return;

        bool annotated = false;

        for (int i = from; i < to && !annotated; i++)
            annotated = content.Rubies.ContainsKey(segments[i].SourceIndex);

        if (!annotated)
            return;

        content.GridParagraphs.Add(segments[from].ParagraphIndex);

        for (int i = from; i < to; i++)
        {
            if (!CarriesGridSpace(content, segments, i))
                continue;

            TextSegment segment = segments[i];
            float baseSize = segment.Source.FontSize > 0 ? segment.Source.FontSize : DefaultRubyBaseSize;

            segment.Width += baseSize * typography.AnnotationGridEm;
            segments[i] = segment;
        }
    }

    /// <summary>
    /// Whether one segment carries the paragraph's grid space, i.e. whether it is the last character of a grid item.
    /// <para>
    /// A grid item is one character - a Han character, a punctuation mark, a full-width space, an inline image - or a
    /// whole Western word: the space between two characters of a Western word is the word's own spacing ("Godot" is
    /// one item, not five), which is why only the last segment of a Latin run takes it. A character that already
    /// carries the room for its own annotation takes nothing more.
    /// </para>
    /// </summary>
    /// <param name="content">Content the annotations were recorded on.</param>
    /// <param name="segments">The prepared segments.</param>
    /// <param name="index">Index of the segment in the document.</param>
    /// <returns>True when the segment should be widened.</returns>
    private static bool CarriesGridSpace(PreparedContent content, List<TextSegment> segments, int index)
    {
        TextSegment segment = segments[index];

        if (segment.Text.Length == 0 || segment.CharClass == CharacterClass.Tab)
            return false;

        // Where the reading of one character is placed, that character's own room is the grid space already.
        foreach (MeasuredRuby ruby in content.Rubies.Values)
        {
            foreach (RubyPiece piece in ruby.Pieces)
            {
                if (piece.ClusterStart + piece.ClusterCount - 1 == index)
                    return false;
            }
        }

        // A Western word is one item: its letters keep their own spacing and the item ends where the run does.
        if (IsWesternRunClass(segment.CharClass))
            return index + 1 >= segments.Count || !IsWesternRunClass(segments[index + 1].CharClass);

        return true;
    }

    /// <summary>Whether a segment of this class is part of a Western word rather than a character of its own.</summary>
    /// <param name="characterClass">Class to test.</param>
    /// <returns>True for Latin letters, digits and the spaces between them.</returns>
    private static bool IsWesternRunClass(CharacterClass characterClass) =>
        characterClass is CharacterClass.Latin or CharacterClass.Space;

    /// <summary>
    /// Base font size used when a source element declares none, so the grid space is a fraction of something.
    /// </summary>
    private const float DefaultRubyBaseSize = 16f;

    /// <summary>
    /// Keep the minimum gap a language asks for between two neighbouring annotations (clreq §5.5.4.1: at least the
    /// width of a Western word space, about a quarter of a character, with the annotations allowed to reach over the
    /// neighbouring base characters to get it).
    /// <para>
    /// The room goes to the base text: the last cluster of the piece on the left is widened, so the base text between
    /// the two runs grows and the annotations move apart with it. Widening a cluster moves the piece that owns it by
    /// half of the widening and everything after it by the whole of it, which is why the amount added is twice the
    /// shortfall - that is what makes the resulting gap the one the convention asks for.
    /// </para>
    /// <para>
    /// This is measured between the pieces of a paragraph in document order, not per line: a break between two
    /// annotations would separate them anyway, so the room is given whether or not they end up on one line. The cap
    /// per gap is an engine choice - the convention states a minimum, not how far a paragraph may be spread for it -
    /// and it is the same cap the jukugo rule uses.
    /// </para>
    /// </summary>
    /// <param name="content">Content the annotations were recorded on.</param>
    /// <param name="segments">The prepared segments.</param>
    /// <param name="from">First segment of the range.</param>
    /// <param name="to">One past the last segment of the range.</param>
    private void ApplyAnnotationGaps(PreparedContent content, List<TextSegment> segments, int from, int to)
    {
        int index = from;

        while (index < to)
        {
            int end = index;

            while (end < to && !IsParagraphBoundary(segments[end].CharClass))
                end++;

            ApplyGapsInParagraph(content, segments, index, end);
            index = end + 1;
        }
    }

    /// <summary>Raise the gaps between the annotations of one paragraph to what its language asks for.</summary>
    /// <param name="content">Content the annotations were recorded on.</param>
    /// <param name="segments">The prepared segments.</param>
    /// <param name="from">First segment of the paragraph.</param>
    /// <param name="to">One past its last segment.</param>
    private void ApplyGapsInParagraph(PreparedContent content, List<TextSegment> segments, int from, int to)
    {
        if (to <= from)
            return;

        ResolvedTypography typography = TypographyFor(segments[from].LanguageTag);

        // An annotation beside its base character takes its room from that character's own advance, so the gap
        // between two beside-set annotations is the reserve's business rather than this pass's.
        if (typography.MinimumAnnotationGapEm <= 0f || typography.RubyPlacement == RubyPlacement.ReserveBeside)
            return;

        var pieces = new List<(int Start, int End, float Width, float BaseSize)>();

        for (int i = from; i < to; i++)
        {
            if (!content.Rubies.TryGetValue(segments[i].SourceIndex, out MeasuredRuby? ruby))
                continue;

            float baseSize = segments[i].Source.FontSize > 0 ? segments[i].Source.FontSize : DefaultRubyBaseSize;

            foreach (RubyPiece piece in ruby.Pieces)
            {
                if (piece.ClusterStart != i || piece.ClusterCount < 1)
                    continue;

                pieces.Add((piece.ClusterStart, piece.ClusterStart + piece.ClusterCount, piece.Width, baseSize));
            }
        }

        if (pieces.Count < 2)
            return;

        pieces.Sort((a, b) => a.Start.CompareTo(b.Start));

        float cap = typography.MinimumAnnotationGapEm * 2f;

        for (int p = 0; p + 1 < pieces.Count; p++)
        {
            (int startLeft, int endLeft, float widthLeft, float baseSize) = pieces[p];
            (int startRight, _, float widthRight, _) = pieces[p + 1];

            if (endLeft <= startLeft || startRight >= to)
                continue;

            // Centres of the two annotations along the line: a piece is centred on the base text it covers, so the
            // distance between the centres and the two widths give the gap between the annotations themselves.
            float leftCentre = (OffsetOf(segments, from, startLeft) + OffsetOf(segments, from, endLeft)) * 0.5f;
            float rightCentre = (OffsetOf(segments, from, startRight) + OffsetOf(segments, from, startRight + 1)) * 0.5f;
            float gap = (rightCentre - (widthRight * 0.5f)) - (leftCentre + (widthLeft * 0.5f));
            float wanted = typography.MinimumAnnotationGapEm * baseSize;

            if (gap >= wanted)
                continue;

            // Half of what is added ends up before the piece that owns the cluster and half after it, so twice the
            // shortfall is what the gap actually grows by.
            float extra = MathF.Min((wanted - gap) * 2f, baseSize * cap);
            int last = endLeft - 1;

            if (last < 0 || last >= segments.Count || extra <= 0f)
                continue;

            TextSegment widened = segments[last];
            widened.Width += extra;
            segments[last] = widened;
        }
    }

    /// <summary>Distance from the start of a paragraph to a cluster of it, in pixels.</summary>
    /// <param name="segments">The prepared segments.</param>
    /// <param name="from">First segment of the paragraph.</param>
    /// <param name="cluster">Cluster index to measure to.</param>
    /// <returns>The distance in pixels.</returns>
    private static float OffsetOf(List<TextSegment> segments, int from, int cluster)
    {
        float offset = 0f;

        for (int i = from; i < cluster && i < segments.Count; i++)
            offset += segments[i].Width;

        return offset;
    }

    /// <summary>
    /// Shape the annotation and cut it into the pieces its distribution asks for.
    /// <para>
    /// Mono gives every base cluster its own piece. A run whose annotation is shorter than the number of base
    /// characters cannot be cut that way without inventing characters, so it is measured as one group piece
    /// instead, and the recorded distribution says so.
    /// </para>
    /// <para>
    /// Whitespace works the way the caller wrote it: a reading is written in whitespace-separated groups when the
    /// caller wants to say which part belongs to which character (<c>"とう きょう"</c> over 東京, <c>"hàn yǔ pīn
    /// yīn"</c> over 汉语拼音), and those separators are not read - they are dropped here, and when there is one group
    /// per base character the annotation is cut where the caller cut it, which is what keeps a reading of uneven
    /// groups (<c>hàn</c> and <c>yǔ</c>) on its own character.
    /// </para>
    /// </summary>
    /// <param name="spec">What the caller asked for.</param>
    /// <param name="rubySize">Annotation font size in pixels.</param>
    /// <param name="baseSize">Size of the text being annotated, in pixels.</param>
    /// <param name="clusters">Cluster indices of the base run.</param>
    /// <param name="fontId">Catalog id of the base element's font.</param>
    /// <param name="typeface">Typeface of that font.</param>
    /// <param name="options">Shaping options (language the annotation is shaped with).</param>
    /// <returns>The measured annotation.</returns>
    private MeasuredRuby ShapeAnnotation(
        RubySpec spec,
        float rubySize,
        float baseSize,
        List<int> clusters,
        ulong fontId,
        SKTypeface typeface,
        in ShapingOptions options)
    {
        var pieces = new List<RubyPiece>();
        (string text, List<int> groups) = WithoutSeparators(spec.Text);
        RubyDistribution distribution = spec.Distribution;

        // Jukugo is a per-character run like mono; what distinguishes it is that the *whole run* is one unit, so
        // it never breaks between its characters — which is what the distribution it was asked for records.
        if (distribution is RubyDistribution.Mono or RubyDistribution.Jukugo && text.Length < clusters.Count)
            distribution = RubyDistribution.Group;

        if (distribution == RubyDistribution.Group)
        {
            pieces.Add(ShapePiece(text, rubySize, baseSize, clusters[0], clusters.Count, fontId, typeface, options));
        }
        else if (groups.Count == clusters.Count)
        {
            // One group per character: cut where the caller cut, which is the only cut that keeps a reading whose
            // groups have different lengths on the characters they belong to.
            for (int p = 0; p < clusters.Count; p++)
            {
                int start = groups[p];
                int end = p + 1 < groups.Count ? groups[p + 1] : text.Length;

                pieces.Add(ShapePiece(
                    text[start..end], rubySize, baseSize, clusters[p], 1, fontId, typeface, options));
            }
        }
        else
        {
            int count = clusters.Count;

            for (int p = 0; p < count; p++)
            {
                int start = p * text.Length / count;
                int end = (p + 1) * text.Length / count;

                if (end <= start)
                    end = start + 1;

                pieces.Add(ShapePiece(
                    text[start..end], rubySize, baseSize, clusters[p], 1, fontId, typeface, options));
            }
        }

        float ascent = 0f;
        float descent = 0f;
        float ink = 0f;

        foreach (RubyPiece piece in pieces)
        {
            if (piece.Ascent > ascent) ascent = piece.Ascent;
            if (piece.Descent > descent) descent = piece.Descent;
            if (piece.InkExtent > ink) ink = piece.InkExtent;
        }

        return new MeasuredRuby
        {
            Distribution = distribution,
            FontSize = rubySize,
            FontId = fontId,
            GroupClusterStart = clusters[0],
            GroupClusterCount = clusters.Count,
            Pieces = pieces,
            Ascent = ascent,
            Descent = descent,
            InkExtent = ink,
        };
    }

    /// <summary>
    /// An annotation's text without the whitespace the caller wrote as a separator, and where each of those groups
    /// of non-whitespace starts in it.
    /// <para>
    /// A reading is written in whitespace-separated groups when the caller wants to say which part belongs to which
    /// character (<c>"とう きょう"</c> over 東京, <c>"hàn yǔ pīn yīn"</c> over 汉语拼音). The separators are not part
    /// of the reading: drawn, they push the annotation off the centre of its character, and counted, they make the
    /// count-based cut fall in the middle of a syllable. So they are dropped here, and the groups are kept so an
    /// annotation with one group per character can be cut where the caller already cut it.
    /// </para>
    /// </summary>
    /// <param name="annotation">Annotation text as the caller wrote it.</param>
    /// <returns>The text without separators, and the start offset of each group in it.</returns>
    private static (string Text, List<int> GroupStarts) WithoutSeparators(string annotation)
    {
        var text = new System.Text.StringBuilder(annotation.Length);
        var starts = new List<int>();
        bool afterASeparator = false;

        foreach (char c in annotation)
        {
            if (char.IsWhiteSpace(c))
            {
                afterASeparator = true;
                continue;
            }

            // A group starts at the first character of the text, and at the first one that follows a separator; the
            // start is recorded before the character that opens the group is appended.
            if (starts.Count == 0 || afterASeparator)
                starts.Add(text.Length);

            afterASeparator = false;
            text.Append(c);
        }

        return (text.ToString(), starts);
    }

    /// <summary>Shape one annotation piece at the annotation font size.</summary>
    /// <param name="text">Annotation text of the piece.</param>
    /// <param name="rubySize">Annotation font size in pixels.</param>
    /// <param name="baseSize">Size of the text being annotated, in pixels.</param>
    /// <param name="clusterStart">First base cluster the piece annotates.</param>
    /// <param name="clusterCount">Number of base clusters the piece annotates.</param>
    /// <param name="fontId">Catalog id of the font it is shaped with.</param>
    /// <param name="typeface">Typeface of that font.</param>
    /// <param name="options">Shaping options.</param>
    /// <returns>The shaped piece.</returns>
    private RubyPiece ShapePiece(
        string text,
        float rubySize,
        float baseSize,
        int clusterStart,
        int clusterCount,
        ulong fontId,
        SKTypeface typeface,
        in ShapingOptions options)
    {
        HarfBuzzTextShaper shaper = GetOrCreateShaper(typeface, rubySize, options);
        Glyph[] glyphs = shaper.ShapeGlyphs(text, fontId, _fontManager);
        (float ascent, float descent, _) = shaper.GetMetrics();

        // A tone mark is not a symbol of the reading: the convention puts it against the corner of the last symbol
        // and gives it no cell of its own, which is a change to the advances and offsets the shaper just produced
        // (clreq §5.5.3.3). Doing it here is what lets the width and the ink below be measured from the glyphs that
        // will actually be drawn, instead of from a reading the renderer would then lay out differently.
        glyphs = BopomofoTone.Place(glyphs, text, rubySize, baseSize, options.IsVertical, ascent, descent);

        float width = 0f;

        foreach (Glyph glyph in glyphs)
            width += glyph.Advance;

        // What the band has to hold: the ink, not the line box. A tone mark rises above the annotation font's ascent
        // (clreq's Bopomofo tone marks, pinyin's diacritics), so a band measured with line metrics would cut it off.
        // Along a line the ink's height is what matters; down a column it is the ink's width that the band holds.
        (float inkLeft, float inkTop, float inkRight, float inkBottom) =
            GlyphInk.Measure(rubySize, glyphs, options.IsVertical);

        float inkExtent = MathF.Max(
            ascent + descent,
            options.IsVertical ? inkRight - inkLeft : inkBottom - inkTop);

        // The ink's own centre across the reading direction; see RubyPiece.InkOffset. A tone mark is placed by moving
        // a glyph's offsets, which is why this has to be read off the glyphs rather than assumed to be zero.
        float inkOffset = options.IsVertical ? (inkLeft + inkRight) * 0.5f : (inkTop + inkBottom) * 0.5f;

        return new RubyPiece
        {
            Text = text,
            ClusterStart = clusterStart,
            ClusterCount = clusterCount,
            Glyphs = glyphs,
            Width = width,
            Ascent = ascent,
            Descent = descent,
            InkStart = options.IsVertical ? inkTop : inkLeft,
            InkEnd = options.IsVertical ? inkBottom : inkRight,
            InkExtent = inkExtent,
            InkOffset = inkOffset,
        };
    }

    /// <summary>
    /// Measure all segments in the list via HarfBuzz (P3).
    /// </summary>
    private void MeasureSegments(List<TextSegment> segments)
    {
        MeasureSegmentsRange(segments, 0, segments.Count);
    }

    /// <summary>
    /// Measure segments in range [start, end) via HarfBuzz.
    /// </summary>
    private void MeasureSegmentsRange(List<TextSegment> segments, int start, int end)
    {
        for (int i = start; i < end; i++)
        {
            var seg = segments[i];
            MeasureSegment(ref seg);
            segments[i] = seg;
        }

        // Reserve layout space for background padding on the first and last segments
        // of each source DrawElement. This ensures line breaking accounts for the padding
        // so adjacent elements are correctly pushed away.
        ApplyBackgroundPadding(segments, start, end);
    }

    /// <summary>
    /// Add background padding width to the first (left) and last (right) segments
    /// of each source DrawElement that has BackgroundPadding set.
    /// Only the outer edges get padding — middle segments are unaffected.
    /// </summary>
    private static void ApplyBackgroundPadding(List<TextSegment> segments, int start, int end)
    {
        int i = start;
        while (i < end)
        {
            var seg = segments[i];
            if (seg.Source.BackgroundPadding.X <= 0)
            {
                i++;
                continue;
            }

            float padX = seg.Source.BackgroundPadding.X;
            int srcIdx = seg.SourceIndex;

            // Find the range [i, j) of segments sharing the same SourceIndex
            int j = i + 1;
            while (j < end && segments[j].SourceIndex == srcIdx)
                j++;

            // Add left padding to first segment
            var first = segments[i];
            first.Width += padX;
            first.MinWidth += padX;
            segments[i] = first;

            // Add right padding to last segment
            var last = segments[j - 1];
            last.Width += padX;
            last.MinWidth += padX;
            segments[j - 1] = last;

            i = j;
        }
    }

    /// <summary>
    /// Measure a single segment. Text segments are shaped with HarfBuzz;
    /// non-text segments get their width from the source DrawElement.
    /// </summary>
    private void MeasureSegment(ref TextSegment segment)
    {
        switch (segment.CharClass)
        {
            case CharacterClass.NonText:
                // Non-text: width comes from the source element's Size.
                // Height distribution depends on VerticalAlignment.
                segment.Width = segment.Source.Size.X;
                var height = segment.Source.Size.Y;
                switch (segment.Source.VerticalAlignment)
                {
                    case InlineVerticalAlignment.Middle:
                        // Center on text baseline: split height equally
                        segment.Ascent = height / 2f;
                        segment.Descent = height / 2f;
                        break;
                    case InlineVerticalAlignment.Bottom:
                        // Bottom of line: all descent
                        segment.Ascent = 0;
                        segment.Descent = height;
                        break;
                    case InlineVerticalAlignment.Baseline:
                    case InlineVerticalAlignment.Top:
                    default:
                        // Top-aligned or baseline: all ascent (existing behavior)
                        segment.Ascent = height;
                        segment.Descent = 0;
                        break;
                }
                break;

            case CharacterClass.Block:
                // Block: width/height comes from BlockInfo, already set by Segmenter.
                // No HarfBuzz measurement needed. Set metrics from block size.
                if (segment.Source.BlockInfo != null)
                {
                    segment.Width = segment.Source.BlockInfo.Size.X;
                    segment.Ascent = segment.Source.BlockInfo.Size.Y;
                    segment.Descent = 0;
                }
                break;

            case CharacterClass.BlockStart:
            case CharacterClass.BlockEnd:
                // Auto-size block markers: zero-width, no measurement needed.
                // Actual size is computed during the layout pass.
                break;

            case CharacterClass.Break:
                // Line breaks: zero width, no measurement needed
                break;

            case CharacterClass.Space or CharacterClass.Tab:
                MeasureTextSegment(ref segment);
                break;

            default:
                MeasureTextSegment(ref segment);
                break;
        }
    }

    /// <summary>
    /// Shape and measure a text segment using HarfBuzz.
    /// Handles font resolution (Godot Font → SKTypeface) and fallback.
    /// </summary>
    private void MeasureTextSegment(ref TextSegment segment)
    {
        var font = segment.Source.Font;
        var fontSize = segment.Source.FontSize > 0 ? segment.Source.FontSize : 16;

        if (font == null)
        {
            // No font specified — use zero metrics
            return;
        }

        // Prefer the id the producer resolved on the main thread. Resolving here touches a Godot
        // resource, which is only legitimate for direct/synchronous engine use on the main thread;
        // the server path always arrives with the id filled in.
        ulong fontId = segment.Source.ResolvedFontId;
        if (fontId == 0)
            fontId = FontCatalog.Shared.Resolve(font);

        if (!FontCatalog.Shared.TryGetTypeface(fontId, out var typeface) || typeface is null)
        {
            // Unresolved font: measure nothing instead of reading a Godot resource on this thread.
            return;
        }

        ResolvedTypography segmentTypography = TypographyFor(segment.LanguageTag);

        // A run that the renderer turns (Latin letters and digits in a vertical layout) is shaped horizontally: it is
        // drawn rotated, so the advances that carry it down the column are the widths the letters need, while a
        // top-to-bottom advance is the em box - which would space the letters out and push the word out of its column.
        bool shapesVertically = segmentTypography.WritingMode != WritingMode.HorizontalTb
            && segment.CharClass != CharacterClass.Latin;

        var shaper = GetOrCreateShaper(typeface, fontSize, new ShapingOptions
        {
            Language = segmentTypography.OpenTypeLanguageTag,
            Direction = DirectionOfSegment(segment),
            IsVertical = shapesVertically,
        });

        // One shaping pass produces both the advances the layout measures with and the glyph indices the
        // renderer will draw, so the two cannot drift apart. The fallback decision stays inside the shaper
        // (it splits the text into runs by glyph coverage).
        string shapedText = segment.DisplayText ?? segment.Text;
        Glyph[] shaped = shaper.ShapeGlyphs(shapedText, fontId, _fontManager);

        // A language whose convention centres its pause and stop marks gets them centred here, whatever corner the
        // face happens to draw them in: the ink is moved inside the glyph's own advance box, so the layout (which
        // measures advances) does not change at all and only the drawing moves (clreq's mainland style against the
        // Hong Kong and Taiwan one). The Japanese convention is the former, and a vertical run reads the font's own
        // vertical forms instead - the corner they sit in is then the font's business.
        if (segmentTypography.CentredPunctuation
            && segmentTypography.WritingMode == WritingMode.HorizontalTb
            && segment.CharClass == CharacterClass.PunctuationPauseStop)
        {
            CentrePunctuationInk(shaped, typeface, fontSize, metricsOf: shaper.GetMetrics(), 0f);
        }

        segment.Glyphs = shaped;
        segment.FontId = fontId;
        segment.GlyphAdvances = new float[shaped.Length];

        float width = 0f;
        for (int g = 0; g < shaped.Length; g++)
        {
            segment.GlyphAdvances[g] = shaped[g].Advance;
            width += shaped[g].Advance;
        }

        // The width is the text's own. A piece that could end a line carries the hyphen it would end it with, and
        // LineBreaker adds that hyphen's width to the fit test for exactly that piece; reserving it here as well
        // would leave a hyphen-wide gap inside every word the breaker did not break.
        segment.Width = width;

        // Compute MinWidth = Width - AdjustableSpace
        segment.MinWidth = segment.Width - segment.AdjustableSpace;
        if (segment.MinWidth < 0f) segment.MinWidth = 0f;

        // Get font metrics
        var metrics = shaper.GetMetrics();
        segment.Ascent = metrics.Ascent;
        segment.Descent = metrics.Descent;
    }

    /// <summary>
    /// Move the ink of pause and stop marks to the middle of their own advance box.
    /// <para>
    /// The box a mark stands in is the advance it occupies, so centring its ink means putting the ink's centre at
    /// half the advance and, across the line, at the middle of the font's ascent and descent - the two halves of the
    /// element's own box. Only the glyph's offsets move: its advance is untouched, which is what keeps line breaking,
    /// justification and every geometry the layout publishes exactly as they were, and makes the change visible in
    /// the picture rather than in a dump.
    /// </para>
    /// </summary>
    /// <param name="glyphs">Shaped glyphs of one segment, adjusted in place.</param>
    /// <param name="typeface">Face the glyphs are drawn with.</param>
    /// <param name="fontSize">Size they are drawn at.</param>
    /// <param name="metricsOf">Ascent and descent of that face at that size.</param>
    /// <param name="unused">Unused; kept out of the signature so callers read the same way.</param>
    private static void CentrePunctuationInk(
        Glyph[] glyphs, SKTypeface typeface, float fontSize, (float Ascent, float Descent, float LineHeight) metricsOf,
        float unused)
    {
        _ = unused;

        using var font = new SKFont(typeface, fontSize);

        for (int g = 0; g < glyphs.Length; g++)
        {
            Glyph glyph = glyphs[g];

            if (glyph.Id > ushort.MaxValue)
                continue;

            using SKPath? path = font.GetGlyphPath((ushort)glyph.Id);

            if (path is null)
                continue;

            SKRect bounds = path.Bounds;

            glyphs[g] = glyph with
            {
                OffsetX = (glyph.Advance * 0.5f) - ((bounds.Left + bounds.Right) * 0.5f),
                OffsetY = ((metricsOf.Descent - metricsOf.Ascent) * 0.5f) - ((bounds.Top + bounds.Bottom) * 0.5f),
            };
        }
    }

    /// <summary>
    /// Get or create a cached HarfBuzzTextShaper for the given typeface, size and shaping options.
    /// <para>
    /// The options are part of the key because a shaper carries them: a shaper created for one language would
    /// otherwise hand those forms to a segment that asked for another language.
    /// </para>
    /// </summary>
    /// <param name="typeface">Typeface to shape with.</param>
    /// <param name="fontSize">Font size in pixels.</param>
    /// <param name="options">Script, language and features the shaper honours.</param>
    /// <returns>A cached shaper.</returns>
    private HarfBuzzTextShaper GetOrCreateShaper(SKTypeface typeface, float fontSize, in ShapingOptions options)
    {
        var key = new ShaperKey(typeface, fontSize, options);
        if (_shaperCache.TryGetValue(key, out var cached))
            return cached;

        var shaper = new HarfBuzzTextShaper(typeface, fontSize, options);
        _shaperCache[key] = shaper;
        return shaper;
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        foreach (var shaper in _shaperCache.Values)
            shaper.Dispose();
        _shaperCache.Clear();

        GC.SuppressFinalize(this);
    }

    /// <summary>
    /// Cache key for HarfBuzzTextShaper instances (typeface + font size + shaping options).
    /// </summary>
    private readonly struct ShaperKey : IEquatable<ShaperKey>
    {
        private readonly SKTypeface _typeface;
        private readonly float _fontSize;
        private readonly ShapingOptions _options;

        public ShaperKey(SKTypeface typeface, float fontSize, in ShapingOptions options)
        {
            _typeface = typeface;
            _fontSize = fontSize;
            _options = options;
        }

        /// <summary>
        /// Value equality of the cache key. The font size is compared exactly on purpose - a key has to
        /// match the size it was created with, and an epsilon would let two different sizes share one
        /// shaper. <c>float.Equals(float)</c> states that intent without a floating point comparison
        /// operator.
        /// </summary>
        /// <param name="other">The key to compare against.</param>
        /// <returns>True when both keys name the same typeface, font size and shaping options.</returns>
        public bool Equals(ShaperKey other) =>
            ReferenceEquals(_typeface, other._typeface)
            && _fontSize.Equals(other._fontSize)
            && _options.Equals(other._options);

        public override bool Equals(object? obj) => obj is ShaperKey other && Equals(other);

        public override int GetHashCode() => HashCode.Combine(
            _typeface != null ? _typeface.GetHashCode() : 0, _fontSize, _options);
    }
}
