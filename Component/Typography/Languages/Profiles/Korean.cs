using GodotNodeExtension.Component.Typography.Core.Model;

namespace GodotNodeExtension.Component.Typography.Languages.Profiles;

/// <summary>Korean (klreq).</summary>
internal static partial class BuiltInProfiles
{
    /// <summary>
    /// Korean (klreq): one-character indent, the Korean prohibition classes, and the narrow sentence marks of
    /// horizontal writing as display forms (klreq §6.1.2).
    /// <para>
    /// The CJK/Latin gap is left at the quarter em the other CJK profiles use: klreq §7.3.2 states that mixing
    /// Hangul with Latin has its own spacing, but this engine has no value from the specification to encode
    /// yet, and a placeholder that says so is better than a citation that does not exist.
    /// </para>
    /// </summary>
    internal static readonly LanguageProfile Korean = new(
        "ko",
        Cjk(1, KinsokuClassSets.KoreanId, "KOR", LetterformSets.Korean,
            LineEndPunctuationPolicy.None),
        "klreq: one-character indent, Korean prohibition classes, narrow sentence marks");
}
