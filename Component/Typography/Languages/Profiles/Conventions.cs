using System.Collections.Generic;
using GodotNodeExtension.Component.Typography.Core.Model;

namespace GodotNodeExtension.Component.Typography.Languages.Profiles;

/// <summary>
/// The profiles the engine ships with, one file per language or per family of languages that share a convention.
/// <para>
/// The profiles carry the values their conventions prescribe: clreq's, jlreq's and klreq's indents, alignment,
/// prohibition class sets and display forms; ilreq's head-line baseline for the Indic scripts. Nothing here is a
/// default for another language: a document that declares no language keeps the engine's historical behaviour
/// through <see cref="NoLanguageAssumption"/>, and that is deliberately the only profile that does.
/// </para>
/// </summary>
/// <summary>
/// The parameter builders the conventions share, and the values more than one of them has in common.
/// </summary>
internal static partial class BuiltInProfiles
{
    /// <summary>
    /// The historical CJK-friendly parameter set, used by the profile that declares no language.
    /// <para>
    /// These are the values the engine had before language profiles existed, kept for the one case where the
    /// caller has not said which language the text is: applying a convention to it would be inventing one.
    /// </para>
    /// </summary>
    private static TypographyParameters LegacyCjkFriendly() => new()
    {
        BoundaryRuleFeature = Core.TypographyFeatureRegistry.KinsokuBoundaryRuleId,
        EnableLineProhibition = true,
        ProhibitionLevel = ProhibitionLevel.Basic,
        EnableCjkLatinSpacing = true,
        CjkLatinSpacingEm = 0.25f,
        EnablePunctuationCompression = true,
        FirstLineIndent = 0,
        Alignment = TextAlignment.Left,
        Direction = TextDirection.LeftToRight,
    };

    /// <summary>
    /// Parameters shared by the CJK conventions: prohibition rules, punctuation compression, the quarter-em
    /// CJK/Latin gap and its compressible and stretchable bounds (clreq §6.3.3, jlreq §3.2.6 state the range as
    /// 1/8 to 1/2 em), justifying alignment and left-to-right direction.
    /// </summary>
    /// <param name="indent">First-line indent in ems (two characters for Chinese, one for Japanese and Korean).</param>
    /// <param name="classSetId">Identifier of the language's prohibition class set.</param>
    /// <param name="openTypeLanguageTag">OpenType language tag the language shapes with.</param>
    /// <param name="letterforms">Display forms the language prefers.</param>
    /// <param name="lineEndPunctuation">What the language does with punctuation that ends a line.</param>
    /// <param name="rubyPlacement">What the language does with the room an annotation needs.</param>
    /// <param name="emphasisSide">Side the language puts emphasis marks on.</param>
    /// <param name="halfWidthOpeningBracketAtLineHead">
    /// Whether an opening bracket at the head of a line may be trimmed to half width.
    /// </param>
    /// <param name="hangingPunctuation">Whether the language lets punctuation hang past the line edge.</param>
    /// <param name="rubyOrientation">
    /// Which way the language sets its annotations; horizontal unless the language writes them as a column.
    /// </param>
    /// <param name="annotationGrid">
    /// Inter-character space the paragraph keeps when it carries annotations beside its characters in horizontal
    /// writing, as a fraction of the base font size (clreq §5.5.3.2's note); 0 to leave the unannotated characters
    /// alone.
    /// </param>
    /// <param name="spreadRubyBaseAtLineStart">
    /// Whether a run whose annotation is wider than itself, at a line's start, keeps the base text at that start and
    /// spreads it to the annotation's width (jlreq §3.3.9's second method).
    /// </param>
    /// <param name="annotationGap">
    /// Smallest gap the language leaves between two neighbouring annotations, as a fraction of the base font size
    /// (clreq §5.5.4.1); 0 when its convention states none.
    /// </param>
    /// <param name="centredPunctuation">
    /// Whether the language centres its pause and stop marks in their box instead of letting them hug a corner
    /// (clreq's mainland style versus the Hong Kong and Taiwan one).
    /// </param>
    /// <returns>The parameter set.</returns>
    private static TypographyParameters Cjk(
        int indent,
        string classSetId,
        string openTypeLanguageTag,
        IReadOnlyList<LetterformSubstitution> letterforms,
        LineEndPunctuationPolicy lineEndPunctuation,
        RubyPlacement rubyPlacement = RubyPlacement.ReserveAbove,
        EmphasisSide emphasisSide = EmphasisSide.Below,
        bool halfWidthOpeningBracketAtLineHead = false,
        HangingPunctuationPolicy hangingPunctuation = HangingPunctuationPolicy.None,
        RubyOrientation rubyOrientation = RubyOrientation.Horizontal,
        float annotationGrid = 0f,
        bool spreadRubyBaseAtLineStart = false,
        float annotationGap = 0f,
        bool centredPunctuation = false) => new()
    {
        BoundaryRuleFeature = Core.TypographyFeatureRegistry.KinsokuBoundaryRuleId,
        EnableLineProhibition = true,
        ProhibitionLevel = ProhibitionLevel.Basic,
        EnableCjkLatinSpacing = true,
        CjkLatinSpacingEm = 0.25f,
        CjkLatinSpacingMinEm = 0.125f,
        CjkLatinSpacingMaxEm = 0.5f,
        EnablePunctuationCompression = true,
        FirstLineIndent = indent,
        Alignment = TextAlignment.Justify,
        Direction = TextDirection.LeftToRight,
        OpenTypeLanguageTag = openTypeLanguageTag,
        Letterforms = letterforms,
        ProhibitionClassSetId = classSetId,
        LineEndPunctuation = lineEndPunctuation,
        HalfWidthOpeningBracketAtLineHead = halfWidthOpeningBracketAtLineHead,
        HangingPunctuation = hangingPunctuation,
        RubyPlacement = rubyPlacement,
        RubyOrientation = rubyOrientation,
        AnnotationGridEm = annotationGrid,
        SpreadRubyBaseAtLineStart = spreadRubyBaseAtLineStart,
        MinimumAnnotationGapEm = annotationGap,
        CentredPunctuation = centredPunctuation,
        EmphasisSide = emphasisSide,
        WritingMode = WritingMode.HorizontalTb,
    };

    /// <summary>
    /// The languages written right to left: their direction belongs to the language (a paragraph that says it is
    /// Arabic is telling the layout which way its text runs), and none of the CJK tailoring applies. What they do
    /// not yet have is bidi resolution for the Latin and digit runs they usually contain; that is the algorithm the
    /// levels and the visual-order assembly are for.
    /// </summary>
    /// <param name="openTypeLanguageTag">OpenType language tag the language shapes with.</param>
    /// <returns>The parameter set.</returns>
    private static TypographyParameters RightToLeft(
        string openTypeLanguageTag) => new()
    {
        BoundaryRuleFeature = Core.TypographyFeatureRegistry.UnicodeBoundaryRuleId,
        EnableLineProhibition = false,
        EnableCjkLatinSpacing = false,
        EnablePunctuationCompression = false,
        FirstLineIndent = 0,
        Alignment = TextAlignment.Left,
        Direction = TextDirection.RightToLeft,
        OpenTypeLanguageTag = openTypeLanguageTag,
        WritingMode = WritingMode.HorizontalTb,
    };

    /// <summary>
    /// Gap the Chinese conventions keep between two neighbouring annotations: "at least the width of a normal Western
    /// space, which is about 1/4 em" (clreq §5.5.4.1). The Japanese conventions state no such figure, so this is not a
    /// default for CJK at large.
    /// </summary>
    private const float ChineseAnnotationGapEm = 0.25f;
}
