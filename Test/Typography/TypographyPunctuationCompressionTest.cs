namespace GodotNodeExtension.Tests.Typography;

using System.Collections.Generic;
using GdUnit4;
using Godot;
using GodotNodeExtension.Component.Typography.Core;
using GodotNodeExtension.Component.Typography.Core.Model;
using static GdUnit4.Assertions;

/// <summary>
/// Pins punctuation squeezing where it meets the glyph geometry: a compressed opening bracket must move its
/// glyph with its box, and the following mark must not be pulled underneath it.
/// </summary>
[TestSuite]
[RequireGodotRuntime]
public class TypographyPunctuationCompressionTest
{
    [TestCase]
    public void OnlyConsecutiveRedundantPunctuationPairsCompress()
    {
        (CharacterClass Left, CharacterClass Right, bool Expected)[] cases =
        [
            (CharacterClass.PunctuationClose, CharacterClass.PunctuationPauseStop, true), // 」。 closing quote + stop
            (CharacterClass.PunctuationPauseStop, CharacterClass.PunctuationClose, true), // 。」 stop + closing quote
            (CharacterClass.PunctuationClose, CharacterClass.PunctuationClose, true),     // 」） adjacent closers
            (CharacterClass.PunctuationPauseStop, CharacterClass.PunctuationPauseStop, true), // ！？
            (CharacterClass.PunctuationClose, CharacterClass.PunctuationOpen, true),     // 」「 adjacent quote marks
            (CharacterClass.PunctuationPauseStop, CharacterClass.PunctuationOpen, true),  // ：「 colon + opening quote
            (CharacterClass.PunctuationOpen, CharacterClass.PunctuationClose, false),    // 「」 an empty quote is not squeezed
            (CharacterClass.PunctuationOpen, CharacterClass.PunctuationPauseStop, false), // 「： opening quote + colon
            (CharacterClass.PunctuationPauseStop, CharacterClass.PunctuationDash, false),
            (CharacterClass.PunctuationEllipsis, CharacterClass.PunctuationPauseStop, false),
            (CharacterClass.PunctuationInterpunct, CharacterClass.PunctuationPauseStop, false),
            (CharacterClass.PunctuationPauseStop, CharacterClass.PunctuationEllipsis, false),
            (CharacterClass.PunctuationPauseStop, CharacterClass.PunctuationInterpunct, false),
            (CharacterClass.PunctuationClose, CharacterClass.Latin, false),
        ];

        foreach ((CharacterClass left, CharacterClass right, bool expected) in cases)
        {
            AssertThat(PunctuationCompressionRules.CompressesLeft(left, right))
                .OverrideFailureMessage($"{left} + {right}")
                .IsEqual(expected);
        }
    }

    [TestCase]
    public void CompressedOpeningBracketMovesItsGlyphWithItsBox()
    {
        var settings = new TypographySettings
        {
            LanguageTag = "zh-Hant",
            MaxWidth = 110f,
            LineSpacing = 1f,
        };
        var element = new DrawElement
        {
            Type = DrawElement.ElementType.Text,
            Text = string.Concat(System.Linq.Enumerable.Repeat("「引號」的內容，測試「壓縮」。", 4)),
            Font = ThemeDB.FallbackFont,
            FontSize = 16,
            Color = new Color(0.1f, 0.1f, 0.1f),
        };

        using var engine = new TypographyEngine(settings);
        List<LayoutLine> lines = engine.PrepareAndLayout([element], out _);

        bool foundCompressedOpening = false;

        foreach (LayoutLine line in lines)
        {
            LayoutElement? previous = null;

            foreach (LayoutElement current in line.Elements)
            {
                if (previous is { } before)
                {
                    AssertThat(current.Position.X)
                        .OverrideFailureMessage("a compressed mark overlapped the glyph before it")
                        .IsGreaterEqual(before.Position.X + before.Size.X - 0.01f);
                }

                if (current.CharClass == CharacterClass.PunctuationOpen
                    && current.GlyphRun is { } glyphs
                    && current.Size.X < current.FontSize - 0.01f)
                {
                    foundCompressedOpening = true;
                    AssertThat(glyphs.Origin.X)
                        .OverrideFailureMessage("an opening bracket's glyph did not follow its compressed box")
                        .IsLess(current.Position.X);
                }

                previous = current;
            }
        }

        AssertThat(foundCompressedOpening).OverrideFailureMessage(
            "the fixture did not compress an opening bracket").IsTrue();
    }
}
