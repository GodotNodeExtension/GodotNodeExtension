using System.Collections.Generic;
using GodotNodeExtension.Component.Typography.Core.Model;
namespace GodotNodeExtension.Component.Typography.Languages;

/// <summary>
/// Typography behaviour that belongs to a <em>language</em> rather than to a request: line-start and
/// line-end prohibition, the spacing rules between scripts, punctuation handling, and the defaults a
/// script convention prescribes for indent, alignment and spacing.
/// <para>
/// This exists because those rules were previously spelled as defaults on
/// <see cref="TypographySettings"/>, which is a per-request object. That made the engine behave as if
/// every document were Chinese (CJK prohibition on, CJK/Latin spacing on) and gave a caller no way to
/// say "this text is English" — the switch that should have been language-owned was request-owned.
/// </para>
/// <para>
/// A profile supplies defaults; a request may still override any of them explicitly, which is what the
/// nullable properties on <see cref="TypographySettings"/> express.
/// </para>
/// </summary>
public sealed class TypographyParameters
{
    /// <summary>
    /// Half a character: the room a beside-set annotation takes from the base character it annotates, and the same
    /// space a paragraph keeps between its other characters when it carries such annotations (clreq §5.5.3.2 and its
    /// note). The two are one quantity because the convention describes one space - the one the annotation sits in -
    /// so a language that reserves one reserves the other.
    /// </summary>
    public const float BesideAnnotationRoomEm = 0.5f;
    /// <summary>
    /// Boundary rule feature that decides break opportunities between characters: the Unicode line breaking
    /// algorithm by default, or a language's own prohibition rules (see
    /// <see cref="Core.TypographyFeatureRegistry"/>).
    /// </summary>
    public string BoundaryRuleFeature { get; init; } = Core.TypographyFeatureRegistry.UnicodeBoundaryRuleId;

    /// <summary>Whether line-start/line-end prohibition rules are applied at all.</summary>
    public bool EnableLineProhibition { get; init; } = true;

    /// <summary>How strict the prohibition rules are (which character classes are affected).</summary>
    public ProhibitionLevel ProhibitionLevel { get; init; } = ProhibitionLevel.Basic;

    /// <summary>Whether a gap is inserted between CJK and Latin runs that were written without one.</summary>
    public bool EnableCjkLatinSpacing { get; init; } = true;

    /// <summary>Width of that gap in ems.</summary>
    public float CjkLatinSpacingEm { get; init; } = 0.25f;

    /// <summary>Whether punctuation may be squeezed to fit a line.</summary>
    public bool EnablePunctuationCompression { get; init; } = true;

    /// <summary>Default first-line indent in ems (0 = none; 2 is the CJK convention).</summary>
    public int FirstLineIndent { get; init; }

    /// <summary>Default paragraph spacing in pixels.</summary>
    public float ParagraphSpacing { get; init; }

    /// <summary>Default extra line spacing in pixels.</summary>
    public float LineSpacing { get; init; }

    /// <summary>Default alignment for paragraphs of this language.</summary>
    public TextAlignment Alignment { get; init; } = TextAlignment.Left;

    /// <summary>Base direction of this language's script.</summary>
    public TextDirection Direction { get; init; } = TextDirection.LeftToRight;

    /// <summary>
    /// OpenType language tag this language shapes with (for example <c>ZHS</c>, <c>ZHT</c>, <c>JAN</c>,
    /// <c>KOR</c>, <c>ENG</c>), or null for no preference.
    /// <para>
    /// It is what makes a font's localized forms reachable: the same code point is drawn differently in
    /// Chinese, Japanese and Korean fonts, and the OpenType <c>locl</c> feature that selects between them is
    /// driven by the language a shaper is told, not by the script. Shaping is also the earliest stage that
    /// can act on a language, so this value travels with the profile into the compile phase.
    /// </para>
    /// </summary>
    public string? OpenTypeLanguageTag { get; init; }

    /// <summary>
    /// Identifier of the hyphenation patterns this language breaks words with (see
    /// <see cref="Core.Hyphenation.HyphenationPatternSets"/>), or null when it does not hyphenate at all.
    /// Chinese, Japanese and Korean leave it null: their text breaks between characters, so a word-level break
    /// would be a rule the language does not have.
    /// </summary>
    public string? HyphenationPatternsId { get; init; }

    /// <summary>Whether this language's display forms (see <see cref="LetterformSubstitution"/>) are applied.</summary>
    public bool EnableLetterformSubstitution { get; init; } = true;

    /// <summary>
    /// Identifier of the character classes this language prohibits at line start and line end; see
    /// <see cref="KinsokuClassSet.Id"/>. Defaults to the engine's historical set.
    /// </summary>
    public string ProhibitionClassSetId { get; init; } = KinsokuClassSets.LegacyId;

    /// <summary>
    /// Lower bound of the CJK/Latin gap in ems: how far a line may compress it when it has to fit. The gap the
    /// layout inserts by default is <see cref="CjkLatinSpacingEm"/>, and the clreq/jlreq range is 1/8 to 1/2 em.
    /// </summary>
    public float CjkLatinSpacingMinEm { get; init; }

    /// <summary>Upper bound of the CJK/Latin gap in ems: how far a justified line may stretch it.</summary>
    public float CjkLatinSpacingMaxEm { get; init; }

    /// <summary>What this language does with the width of punctuation that ends a line.</summary>
    public LineEndPunctuationPolicy LineEndPunctuation { get; init; } = LineEndPunctuationPolicy.HalfWidthOnOverflow;

    /// <summary>Writing mode this language is laid out in; only horizontal is implemented.</summary>
    public WritingMode WritingMode { get; init; } = WritingMode.HorizontalTb;

    /// <summary>
    /// Whether this language lets a punctuation mark hang past the line's end edge (clreq §6.1.3 allows it for
    /// simplified Chinese; jlreq §3.8.2 advises against it in mixed text).
    /// </summary>
    public HangingPunctuationPolicy HangingPunctuation { get; init; }

    /// <summary>
    /// Whether an opening bracket at the head of a line may have its empty leading half trimmed. Both clreq
    /// §6.3.2.3 and jlreq §3.1.5 describe the adjustment.
    /// </summary>
    public bool HalfWidthOpeningBracketAtLineHead { get; init; }

    /// <summary>
    /// What this language does with the room an annotation needs: above the line, beside the base text, or
    /// nothing at all (the annotation then falls into the line gap the author's spacing provides).
    /// </summary>
    public RubyPlacement RubyPlacement { get; init; } = RubyPlacement.ReserveAbove;

    /// <summary>
    /// Which way this language sets the annotation itself: along the line, or down a column of its own. It is
    /// independent of <see cref="WritingMode"/> - Traditional Chinese sets Bopomofo as a column beside the base
    /// character in horizontal writing too (clreq §5.5.3.1).
    /// </summary>
    public RubyOrientation RubyOrientation { get; init; } = RubyOrientation.Horizontal;

    /// <summary>
    /// Inter-character space a paragraph keeps between its characters when this language sets its annotations beside
    /// the base text in horizontal writing, as a fraction of the base font size.
    /// <para>
    /// clreq §5.5.3.2's note asks for at least half a character there, and asks for it to hold for the characters that
    /// carry no annotation as well - punctuation, Western words and the spaces of a first-line indent included - which
    /// is what keeps such a paragraph on a grid. It is the same space the annotated characters take (see
    /// <see cref="RubyPlacement.ReserveBeside"/>), so this value decides whether the rest of the paragraph keeps it
    /// too: 0 leaves them alone, which is what every language that does not annotate beside the text wants.
    /// </para>
    /// </summary>
    public float AnnotationGridEm { get; init; }

    /// <summary>
    /// Whether a run whose annotation is wider than the run itself, at the start of a line, keeps the base text at
    /// the line's start and spreads it to the annotation's width.
    /// <para>
    /// jlreq §3.3.9 states two ways to keep a long annotation inside the area: line the annotation's start up with the
    /// line's start and push the base text in by the overhang, or line the <em>base text's</em> start up with the
    /// line's start and change the two's relation. JIS X 4051 gives the distribution for the second as one gap
    /// between the base characters plus one after the run, all equal. The engine can do either; this states which one
    /// the language's own convention prefers, and it is the second only where the convention names it.
    /// </para>
    /// </summary>
    public bool SpreadRubyBaseAtLineStart { get; init; }

    /// <summary>
    /// Smallest gap this language leaves between two neighbouring annotations, as a fraction of the base font size;
    /// 0 when the language states none.
    /// <para>
    /// clreq §5.5.4.1 asks for at least the width of a Western word space - about a quarter of a character - between
    /// two adjacent annotations, and allows them to reach over the neighbouring base characters to get it. jlreq's
    /// conventions state no such figure: their 熟語ルビ rule only has neighbouring annotations borrow room from the
    /// base so that each one stays centred over its own character, which is what the engine does for a jukugo
    /// annotation. This is therefore a language's own value rather than an engine default.
    /// </para>
    /// </summary>
    public float MinimumAnnotationGapEm { get; init; }

    /// <summary>
    /// Whether this language centres its pause and stop marks in their box rather than letting them hug one corner.
    /// <para>
    /// clreq names the two styles the Chinese conventions use: the mainland "GB" style, in which a comma or a full
    /// stop sits against the lower-left of its em box, and the Hong Kong and Taiwan style, in which the same mark is
    /// centred in it. Which one a face draws is its own design, and a face that knows only one of them gives the other
    /// language the wrong mark, so the engine compensates by moving the ink where the language's style puts it. The
    /// Japanese convention (jlreq §3.1.2: lower left in horizontal, upper right in vertical) is the former, and a
    /// vertical run already gets the font's own vertical forms.
    /// </para>
    /// </summary>
    public bool CentredPunctuation { get; init; }

    /// <summary>
    /// Which of an element's own baselines sits on the line's baseline by default in this language
    /// (see <see cref="BaselineKind"/>).
    /// <para>
    /// This is a convention, not a style choice: scripts differ in where their text hangs. Latin, Greek and the
    /// right-to-left scripts sit on the letters' seat; Han, kana and Hangul on the square frame's lower edge; and the
    /// Indic scripts hang from their head line, with the text below it. The engine's default is the letters' seat,
    /// which is what a language that states nothing gets.
    /// </para>
    /// </summary>
    public BaselineKind Baseline { get; init; } = BaselineKind.Alphabetic;

    /// <summary>Which side of the base characters this language puts its emphasis marks on.</summary>
    public EmphasisSide EmphasisSide { get; init; } = EmphasisSide.Below;

    /// <summary>
    /// Emphasis mark size in ems. A convention value rather than a figure any specification states, kept in one
    /// place so it can be tuned once and so a dump records what it was.
    /// </summary>
    public float EmphasisMarkSizeEm { get; init; } = 0.25f;

    /// <summary>
    /// Display forms this language prefers: quotation marks, ellipsis, sentence marks. Empty for a language
    /// that does not rewrite anything, which is why an undeclared language changes no output.
    /// </summary>
    public IReadOnlyList<LetterformSubstitution> Letterforms { get; init; } = [];
}
