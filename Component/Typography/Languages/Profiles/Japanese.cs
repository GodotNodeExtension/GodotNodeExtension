using GodotNodeExtension.Component.Typography.Core.Model;

namespace GodotNodeExtension.Component.Typography.Languages.Profiles;

/// <summary>Japanese (jlreq).</summary>
internal static partial class BuiltInProfiles
{
    /// <summary>
    /// Japanese (jlreq): one-character indent, the Japanese prohibition classes (which stop lines at small kana
    /// and prolonged sound marks, and which Chinese does not) and the half em after a line-ending stop kept
    /// uncompressible (jlreq §3.1.9) instead of being trimmed the way Chinese trims it.
    /// </summary>
    internal static readonly LanguageProfile Japanese = new(
        "ja",
        Cjk(1, KinsokuClassSets.JapaneseId, "JAN", LetterformSets.Japanese,
            LineEndPunctuationPolicy.PreserveHalfEm,
            RubyPlacement.OverflowBetweenLines, EmphasisSide.Above, true,
            HangingPunctuationPolicy.NotInMixedText, spreadRubyBaseAtLineStart: true),
        "jlreq: one-character indent, Japanese prohibition classes, half em after a stop preserved");
}
