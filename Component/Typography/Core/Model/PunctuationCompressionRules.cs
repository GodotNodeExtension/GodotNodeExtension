namespace GodotNodeExtension.Component.Typography.Core.Model;

/// <summary>
/// Which adjacent punctuation marks may lose the blank half between them. Chinese full-width marks carry empty
/// space on one side: an opening mark has it on the leading side, while a closing mark or pause/stop has it on the
/// trailing side. Compression removes the redundant trailing blank of the left mark; opening marks are handled at
/// the line head separately.
/// </summary>
public static class PunctuationCompressionRules
{
    /// <summary>Whether the left mark gives up its trailing blank when it follows the right mark directly.</summary>
    /// <param name="left">Class of the mark on the left.</param>
    /// <param name="right">Class of the mark on the right.</param>
    /// <returns>True for a compressible consecutive punctuation pair.</returns>
    public static bool CompressesLeft(CharacterClass left, CharacterClass right)
    {
        bool leftCarriesTrailingBlank = left is CharacterClass.PunctuationClose
            or CharacterClass.PunctuationPauseStop;

        bool rightStartsNewMark = right is CharacterClass.PunctuationClose
            or CharacterClass.PunctuationPauseStop
            or CharacterClass.PunctuationOpen;

        return leftCarriesTrailingBlank && rightStartsNewMark;
    }
}
