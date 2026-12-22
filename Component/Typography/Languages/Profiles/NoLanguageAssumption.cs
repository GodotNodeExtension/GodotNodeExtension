namespace GodotNodeExtension.Component.Typography.Languages.Profiles;

/// <summary>
/// The profile that declares nothing: what a document that names no language is laid out with.
/// </summary>
internal static partial class BuiltInProfiles
{
    /// <summary>
    /// The "no language assumption" profile. It carries the legacy CJK-friendly values because that is
    /// what the engine did for every document; it is a statement about history, not a claim that
    /// undeclared text is Chinese. It also names no OpenType language, so undeclared text shapes exactly as
    /// it always did.
    /// </summary>
    internal static readonly LanguageProfile NoLanguageAssumption = new(
        "und",
        LegacyCjkFriendly(),
        "no language declared; keeps the pre-profile behaviour");
}
