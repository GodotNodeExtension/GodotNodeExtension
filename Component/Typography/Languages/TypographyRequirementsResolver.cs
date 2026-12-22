using GodotNodeExtension.Component.Typography.Core.Model;

namespace GodotNodeExtension.Component.Typography.Languages;

/// <summary>
/// Merges the language profile's soft-rule defaults with the request and paragraph overrides. The first
/// non-null value wins, so the order is paragraph → document → language.
/// </summary>
internal static class TypographyRequirementsResolver
{
    /// <summary>Resolve the requirements for one paragraph.</summary>
    /// <param name="profile">Language parameters supplying the defaults.</param>
    /// <param name="document">Document-level overrides, or null.</param>
    /// <param name="paragraph">Paragraph-level overrides, or null.</param>
    /// <returns>A requirements value with every field resolved.</returns>
    public static TypographyRequirements Resolve(
        TypographyParameters profile,
        TypographyRequirements? document,
        TypographyRequirements? paragraph) =>
        new()
        {
            FirstLineIndent = Pick(paragraph?.FirstLineIndent, document?.FirstLineIndent, profile.FirstLineIndent),
            EnableLineProhibition = Pick(
                paragraph?.EnableLineProhibition,
                document?.EnableLineProhibition,
                profile.EnableLineProhibition),
            ProhibitionLevel = Pick(
                paragraph?.ProhibitionLevel,
                document?.ProhibitionLevel,
                profile.ProhibitionLevel),
            EnableCjkLatinSpacing = Pick(
                paragraph?.EnableCjkLatinSpacing,
                document?.EnableCjkLatinSpacing,
                profile.EnableCjkLatinSpacing),
            CjkLatinSpacingEm = Pick(
                paragraph?.CjkLatinSpacingEm,
                document?.CjkLatinSpacingEm,
                profile.CjkLatinSpacingEm),
            CjkLatinSpacingMinEm = Pick(
                paragraph?.CjkLatinSpacingMinEm,
                document?.CjkLatinSpacingMinEm,
                profile.CjkLatinSpacingMinEm),
            CjkLatinSpacingMaxEm = Pick(
                paragraph?.CjkLatinSpacingMaxEm,
                document?.CjkLatinSpacingMaxEm,
                profile.CjkLatinSpacingMaxEm),
            EnablePunctuationCompression = Pick(
                paragraph?.EnablePunctuationCompression,
                document?.EnablePunctuationCompression,
                profile.EnablePunctuationCompression),
            LineEndPunctuation = Pick(
                paragraph?.LineEndPunctuation,
                document?.LineEndPunctuation,
                profile.LineEndPunctuation),
            HangingPunctuation = Pick(
                paragraph?.HangingPunctuation,
                document?.HangingPunctuation,
                profile.HangingPunctuation),
            HalfWidthOpeningBracketAtLineHead = Pick(
                paragraph?.HalfWidthOpeningBracketAtLineHead,
                document?.HalfWidthOpeningBracketAtLineHead,
                profile.HalfWidthOpeningBracketAtLineHead),
            CentredPunctuation = Pick(
                paragraph?.CentredPunctuation,
                document?.CentredPunctuation,
                profile.CentredPunctuation),
            EnableHyphenation = Pick(
                paragraph?.EnableHyphenation,
                document?.EnableHyphenation,
                profile.HyphenationPatternsId is not null),
            EnableLetterformSubstitution = Pick(
                paragraph?.EnableLetterformSubstitution,
                document?.EnableLetterformSubstitution,
                profile.EnableLetterformSubstitution),
            Alignment = Pick(paragraph?.Alignment, document?.Alignment, profile.Alignment),
            Orphans = Pick(paragraph?.Orphans, document?.Orphans, 2),
            Widows = Pick(paragraph?.Widows, document?.Widows, 2),
            KeepWithNext = Pick(paragraph?.KeepWithNext, document?.KeepWithNext, false),
            HeadingAtPageBottom = Pick(paragraph?.HeadingAtPageBottom, document?.HeadingAtPageBottom, true),
            PageFill = Pick(paragraph?.PageFill, document?.PageFill, PageFillPolicy.Ragged),
            AllowPageOverfull = Pick(paragraph?.AllowPageOverfull, document?.AllowPageOverfull, false),
            RubyPlacement = Pick(paragraph?.RubyPlacement, document?.RubyPlacement, profile.RubyPlacement),
            RubyOrientation = Pick(paragraph?.RubyOrientation, document?.RubyOrientation, profile.RubyOrientation),
            MinimumAnnotationGapEm = Pick(
                paragraph?.MinimumAnnotationGapEm,
                document?.MinimumAnnotationGapEm,
                profile.MinimumAnnotationGapEm),
            SpreadRubyBaseAtLineStart = Pick(
                paragraph?.SpreadRubyBaseAtLineStart,
                document?.SpreadRubyBaseAtLineStart,
                profile.SpreadRubyBaseAtLineStart),
            EmphasisSide = Pick(paragraph?.EmphasisSide, document?.EmphasisSide, profile.EmphasisSide),
            EmphasisMarkSizeEm = Pick(
                paragraph?.EmphasisMarkSizeEm,
                document?.EmphasisMarkSizeEm,
                profile.EmphasisMarkSizeEm),
            Baseline = Pick(paragraph?.Baseline, document?.Baseline, profile.Baseline),
        };

    private static T Pick<T>(T? paragraph, T? document, T profile) where T : struct =>
        paragraph ?? document ?? profile;
}
