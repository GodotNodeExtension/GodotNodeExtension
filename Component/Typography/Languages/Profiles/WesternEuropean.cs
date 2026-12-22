using GodotNodeExtension.Component.Typography.Core.Model;

namespace GodotNodeExtension.Component.Typography.Languages.Profiles;

/// <summary>
/// The Western European languages: Western line breaking (UAX #14) and hyphenation, no CJK tailoring.
/// </summary>
internal static partial class BuiltInProfiles
{
    /// <summary>
    /// English: Western line breaking per UAX #14, and none of the CJK-only behaviours — no prohibition
    /// rules, no CJK/Latin gap, no punctuation squeezing, and a left-aligned paragraph with no indent.
    /// </summary>
    internal static readonly LanguageProfile English = new(
        "en",
        new TypographyParameters
        {
            BoundaryRuleFeature = Core.TypographyFeatureRegistry.UnicodeBoundaryRuleId,
            EnableLineProhibition = false,
            EnableCjkLatinSpacing = false,
            EnablePunctuationCompression = false,
            FirstLineIndent = 0,
            Alignment = TextAlignment.Left,
            Direction = TextDirection.LeftToRight,
            OpenTypeLanguageTag = "ENG",
            HyphenationPatternsId = Core.Hyphenation.HyphenationPatternSets.EnUsId,
        },
        "Western line breaking (UAX #14) and American English hyphenation");

    /// <summary>
    /// British English: the same shape as <c>en</c> with its own hyphenation patterns (the spelling differs from
    /// American English, and so do the places a word may break).
    /// </summary>
    internal static readonly LanguageProfile EnglishBritish = new(
        "en-GB",
        new TypographyParameters
        {
            BoundaryRuleFeature = Core.TypographyFeatureRegistry.UnicodeBoundaryRuleId,
            EnableLineProhibition = false,
            EnableCjkLatinSpacing = false,
            EnablePunctuationCompression = false,
            FirstLineIndent = 0,
            Alignment = TextAlignment.Left,
            Direction = TextDirection.LeftToRight,
            OpenTypeLanguageTag = "ENG",
            HyphenationPatternsId = Core.Hyphenation.HyphenationPatternSets.EnGbId,
        },
        "British English: Western line breaking with British hyphenation patterns");

    /// <summary>
    /// German: Western line breaking with German hyphenation. The 1996 orthography's patterns are the ones the
    /// hyph-utf8 package carries as <c>de-1996</c>.
    /// </summary>
    internal static readonly LanguageProfile German = new(
        "de",
        new TypographyParameters
        {
            BoundaryRuleFeature = Core.TypographyFeatureRegistry.UnicodeBoundaryRuleId,
            EnableLineProhibition = false,
            EnableCjkLatinSpacing = false,
            EnablePunctuationCompression = false,
            FirstLineIndent = 0,
            Alignment = TextAlignment.Left,
            Direction = TextDirection.LeftToRight,
            OpenTypeLanguageTag = "DEU",
            HyphenationPatternsId = Core.Hyphenation.HyphenationPatternSets.GermanId,
        },
        "German: Western line breaking with German hyphenation patterns");

    /// <summary>French: Western line breaking with French hyphenation.</summary>
    internal static readonly LanguageProfile French = new(
        "fr",
        new TypographyParameters
        {
            BoundaryRuleFeature = Core.TypographyFeatureRegistry.UnicodeBoundaryRuleId,
            EnableLineProhibition = false,
            EnableCjkLatinSpacing = false,
            EnablePunctuationCompression = false,
            FirstLineIndent = 0,
            Alignment = TextAlignment.Left,
            Direction = TextDirection.LeftToRight,
            OpenTypeLanguageTag = "FRA",
            HyphenationPatternsId = Core.Hyphenation.HyphenationPatternSets.FrenchId,
        },
        "French: Western line breaking with French hyphenation patterns");
}
