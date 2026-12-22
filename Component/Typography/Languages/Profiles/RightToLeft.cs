namespace GodotNodeExtension.Component.Typography.Languages.Profiles;

/// <summary>
/// The languages written right to left: the direction belongs to the language, and none of the CJK tailoring applies.
/// </summary>
internal static partial class BuiltInProfiles
{
    /// <summary>Arabic: right-to-left, with the Unicode line breaking algorithm and no CJK tailoring.</summary>
    internal static readonly LanguageProfile Arabic = new(
        "ar",
        RightToLeft("ARA"),
        "right-to-left, Unicode line breaking, no CJK tailoring (bidi resolution not implemented yet)");

    /// <summary>Hebrew: the same shape as Arabic, with its own OpenType language tag.</summary>
    internal static readonly LanguageProfile Hebrew = new(
        "he",
        RightToLeft("IWR"),
        "right-to-left, Unicode line breaking, no CJK tailoring (bidi resolution not implemented yet)");
}
