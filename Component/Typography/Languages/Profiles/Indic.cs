using GodotNodeExtension.Component.Typography.Core.Model;

namespace GodotNodeExtension.Component.Typography.Languages.Profiles;

/// <summary>
/// The Indic conventions (ilreq), which are written for a *script* rather than for one of the languages that use it:
/// every language written in a given Indic script shares the same parameter set, and each is registered under its own
/// tag so that a document declaring Marathi or Tamil lands on it by name.
/// <para>
/// What they have in common is where the text sits: an Indic script hangs from its head line, so the line's baseline is
/// the top of the character box and the whole of the glyphs' body is below it. Line breaking is the Unicode algorithm
/// with no CJK tailoring, and there is no first-line indent.
/// </para>
/// </summary>
internal static partial class BuiltInProfiles
{
    /// <summary>Hindi, written in Devanagari.</summary>
    internal static readonly LanguageProfile Hindi = Indic("hi", "HIN", "Devanagari");

    /// <summary>Marathi, written in Devanagari.</summary>
    internal static readonly LanguageProfile Marathi = Indic("mr", "MAR", "Devanagari");

    /// <summary>Nepali, written in Devanagari.</summary>
    internal static readonly LanguageProfile Nepali = Indic("ne", "NEP", "Devanagari");

    /// <summary>Bengali, written in the Bengali-Assamese script.</summary>
    internal static readonly LanguageProfile Bengali = Indic("bn", "BEN", "Bengali");

    /// <summary>Punjabi, written in Gurmukhi.</summary>
    internal static readonly LanguageProfile Punjabi = Indic("pa", "PAN", "Gurmukhi");

    /// <summary>Gujarati.</summary>
    internal static readonly LanguageProfile Gujarati = Indic("gu", "GUJ", "Gujarati");

    /// <summary>Tamil.</summary>
    internal static readonly LanguageProfile Tamil = Indic("ta", "TAM", "Tamil");

    /// <summary>Telugu.</summary>
    internal static readonly LanguageProfile Telugu = Indic("te", "TEL", "Telugu");

    /// <summary>Kannada.</summary>
    internal static readonly LanguageProfile Kannada = Indic("kn", "KAN", "Kannada");

    /// <summary>Malayalam.</summary>
    internal static readonly LanguageProfile Malayalam = Indic("ml", "MAL", "Malayalam");

    /// <summary>Sinhala, which the Indic conventions cover as well.</summary>
    internal static readonly LanguageProfile Sinhala = Indic("si", "SNH", "Sinhala");

    /// <summary>
    /// One Indic language: the conventions of its script, plus the two things that are its own - the tag it answers
    /// to and the OpenType language tag its face draws its localized forms with.
    /// </summary>
    /// <param name="tag">BCP-47 tag the profile answers to.</param>
    /// <param name="openTypeLanguageTag">Language system its face shapes with (for example <c>HIN</c>).</param>
    /// <param name="script">Name of the script, for the profile's description.</param>
    /// <returns>The profile.</returns>
    private static LanguageProfile Indic(string tag, string openTypeLanguageTag, string script) => new(
        tag,
        new TypographyParameters
        {
            BoundaryRuleFeature = Core.TypographyFeatureRegistry.UnicodeBoundaryRuleId,
            EnableLineProhibition = false,
            EnableCjkLatinSpacing = false,
            EnablePunctuationCompression = false,
            FirstLineIndent = 0,
            Alignment = TextAlignment.Left,
            Direction = TextDirection.LeftToRight,
            OpenTypeLanguageTag = openTypeLanguageTag,

            // The head line: an Indic script hangs from it, so the line's baseline is the top of the character box.
            Baseline = BaselineKind.Hanging,
        },
        $"ilreq: {script}, hangs from its head line, Unicode line breaking, no CJK tailoring");
}
