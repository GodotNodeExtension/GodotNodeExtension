using GodotNodeExtension.Component.Typography.Core.Model;

namespace GodotNodeExtension.Component.Typography.Languages.Profiles;

/// <summary>
/// The Chinese conventions (clreq): simplified, traditional, and the generic Chinese fallback.
/// </summary>
internal static partial class BuiltInProfiles
{
    /// <summary>
    /// Simplified Chinese (clreq): two-character first-line indent, justifying alignment, the Chinese
    /// prohibition classes (whose basic level does not prohibit the ellipsis at line start — that is the strict
    /// level) and the Chinese line-end punctuation width.
    /// </summary>
    internal static readonly LanguageProfile ChineseSimplified = new(
        "zh-Hans",
        Cjk(2, KinsokuClassSets.ChineseId, "ZHS", LetterformSets.SimplifiedChinese,
            LineEndPunctuationPolicy.HalfWidthOnOverflow,
            RubyPlacement.ReserveAbove, EmphasisSide.Below, true, HangingPunctuationPolicy.Allowed,
            annotationGap: ChineseAnnotationGapEm),
        "clreq: two-character indent, Chinese classes, Chinese punctuation width, hanging punctuation");

    /// <summary>
    /// Traditional Chinese: the simplified values with the traditional display forms (corner brackets and the
    /// centered ellipsis), and Bopomofo where the convention puts it - beside the base character, in a column of
    /// its own (clreq §5.5.3.1/§5.5.3.2). The annotation takes its room from the base advance rather than from
    /// the line's height, so the line is the same height with or without annotations, which is what §5.5.3.2's
    /// notes ask for.
    /// </summary>
    internal static readonly LanguageProfile ChineseTraditional = new(
        "zh-Hant",
        Cjk(2, KinsokuClassSets.ChineseId, "ZHT", LetterformSets.TraditionalChinese,
            LineEndPunctuationPolicy.HalfWidthOnOverflow,
            RubyPlacement.ReserveBeside, EmphasisSide.Below, true, HangingPunctuationPolicy.VerticalOnly,
            rubyOrientation: RubyOrientation.Vertical,
            annotationGrid: TypographyParameters.BesideAnnotationRoomEm,
            annotationGap: ChineseAnnotationGapEm,
            centredPunctuation: true),
        "clreq: two-character indent, traditional display forms, Bopomofo beside the base text");

    /// <summary>Generic Chinese, the fallback for any <c>zh-*</c> tag; currently the simplified parameter set.</summary>
    internal static readonly LanguageProfile GenericChinese = new(
        "zh",
        Cjk(2, KinsokuClassSets.ChineseId, "ZHS", LetterformSets.SimplifiedChinese,
            LineEndPunctuationPolicy.HalfWidthOnOverflow,
            annotationGap: ChineseAnnotationGapEm),
        "generic Chinese; currently defers to the simplified parameter set");
}
