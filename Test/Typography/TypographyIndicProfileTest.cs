namespace GodotNodeExtension.Tests.Typography;

using GdUnit4;
using Godot;
using GodotNodeExtension.Component.Typography.Core;
using GodotNodeExtension.Component.Typography.Core.Model;
using GodotNodeExtension.Component.Typography.Languages;
using static GdUnit4.Assertions;

/// <summary>
/// The Indic profile: Devanagari hangs from its head line, breaks by the Unicode algorithm, and carries none of the
/// CJK tailoring (ilreq).
/// <para>
/// The profile exists because the script's conventions are not the Latin ones: its text hangs below the head line, so
/// the line's baseline is the top of the character box - which is the one thing a caller would otherwise have to state
/// on every element. The cases pin what the profile says, that a caller's own statement still wins over it, and that
/// the choice is visible in the geometry: Devanagari sits below the line's baseline where Latin sits on it.
/// </para>
/// </summary>
[TestSuite]
[RequireGodotRuntime]
public class TypographyIndicProfileTest
{
    /// <summary>The profile's parameters, and that the languages of every Indic script registered resolve to them.</summary>
    [TestCase]
    public void DevanagariHangsFromItsHeadLineAndKeepsNoCjkTailoring()
    {
        foreach (string tag in new[] { "hi", "hi-IN", "mr", "ne", "bn", "pa", "gu", "ta", "te", "kn", "ml", "si" })
        {
            ResolvedTypography typography = LanguageProfileRegistry.Shared.Resolve(
                new TypographySettings { LanguageTag = tag });

            AssertThat(typography.Baseline).OverrideFailureMessage(
                $"{tag}: text does not hang from its head line").IsEqual(BaselineKind.Hanging);

            AssertThat(typography.EnableLineProhibition).OverrideFailureMessage(
                $"{tag}: CJK prohibition rules are on").IsFalse();
            AssertThat(typography.EnableCjkLatinSpacing).OverrideFailureMessage(
                $"{tag}: the CJK/Latin gap is on").IsFalse();
            AssertThat(typography.EnablePunctuationCompression).OverrideFailureMessage(
                $"{tag}: punctuation squeezing is on").IsFalse();

            AssertThat(typography.FirstLineIndent).OverrideFailureMessage(
                $"{tag}: the paragraph is indented").IsEqual(0);
            AssertThat(typography.Alignment).IsEqual(TextAlignment.Left);
            AssertThat(typography.Direction).IsEqual(TextDirection.LeftToRight);
            AssertThat(typography.BoundaryRuleFeature).IsEqual(TypographyFeatureRegistry.UnicodeBoundaryRuleId);
        }
    }

    /// <summary>A caller's own baseline still wins over the language's.</summary>
    [TestCase]
    public void ARequestOverridesTheLanguagesBaseline()
    {
        ResolvedTypography typography = LanguageProfileRegistry.Shared.Resolve(new TypographySettings
        {
            LanguageTag = "hi",
            Baseline = BaselineKind.Alphabetic,
        });

        AssertThat(typography.Baseline).OverrideFailureMessage(
            "the request's baseline did not win over the language's").IsEqual(BaselineKind.Alphabetic);
    }

    /// <summary>
    /// Devanagari hangs below the line's baseline, where Latin sits on it: the element's box top is at the line's top
    /// and its baseline is the whole box below that, so the glyphs are drawn under the line rather than on it.
    /// </summary>
    [TestCase]
    public void DevanagariSitsBelowTheLineWhileLatinSitsOnIt()
    {
        float latinBaselineRow = BaselineRow("Hi", "en");
        float devanagariBaselineRow = BaselineRow("\u0926\u0947", "hi");

        // The hanging baseline is the box' top: nothing of the box stands above the line, and the whole of it hangs
        // below it - where Latin's baseline is an ascent below its box' top, so its letters are drawn above the line.
        AssertThat(Mathf.Abs(devanagariBaselineRow) < 0.01f).OverrideFailureMessage(
            $"Devanagari's baseline sits {devanagariBaselineRow:F3}px below its box' top, so the head-line convention "
            + "is not being applied").IsTrue();

        AssertThat(latinBaselineRow > 0.5f).OverrideFailureMessage(
            "the Latin fixture's baseline is at its box' top, so this case has nothing to compare against").IsTrue();

        AssertThat(BoxHeight("\u0926\u0947", "hi") > 0f).IsTrue();
    }

    /// <summary>
    /// A run of an Indic script inside a document that declared something else is read as that script's profile: the
    /// script says what the conventions are, and the engine has one profile per script it supports.
    /// </summary>
    [TestCase]
    public void AnIndicRunIsReadAsItsScriptsProfile()
    {
        // One character per script, and the language the engine reads it as.
        (string Text, string Expected)[] scripts =
        [
            ("\u0926", "hi"), // Devanagari
            ("\u09AC", "bn"), // Bengali
            ("\u0A2A", "pa"), // Gurmukhi
            ("\u0A97", "gu"), // Gujarati
            ("\u0BA4", "ta"), // Tamil
            ("\u0C24", "te"), // Telugu
            ("\u0C95", "kn"), // Kannada
            ("\u0D15", "ml"), // Malayalam
            ("\u0D9A", "si"), // Sinhala
        ];

        foreach ((string text, string expected) in scripts)
        {
            var element = new DrawElement
            {
                Type = DrawElement.ElementType.Text,
                Text = text,
                Font = ThemeDB.FallbackFont,
                FontSize = 16,
                Color = new Color(0.1f, 0.1f, 0.1f),
            };

            DrawElement[] elements = [element];

            using var engine = new TypographyEngine(new TypographySettings
            {
                MaxWidth = 200f,
                LanguageTag = "en",
                FirstLineIndent = 0,
                Alignment = TextAlignment.Left,
            });

            PreparedContent prepared = engine.Prepare(elements);
            TextSegment segment = prepared.Segments[0];

            AssertThat(segment.LanguageTag).OverrideFailureMessage(
                $"a run of U+{(int)text[0]:X4} in an English document resolved to {segment.LanguageTag} instead of "
                + $"{expected}").IsEqual(expected);
            AssertThat(segment.LanguageInferred).OverrideFailureMessage(
                $"the run of U+{(int)text[0]:X4} is not reported as inferred from its characters").IsTrue();
        }
    }

    /// <summary>How far the element's baseline sits below its box' top, for the language given.</summary>
    /// <param name="text">Text to lay out.</param>
    /// <param name="languageTag">Language its paragraph declares.</param>
    /// <returns>The distance in pixels.</returns>
    private static float BaselineRow(string text, string languageTag)
    {
        LayoutElement element = LayOut(text, languageTag);

        return element.BaselineY - element.Position.Y;
    }

    /// <summary>Height of the element's box, for the language given.</summary>
    /// <param name="text">Text to lay out.</param>
    /// <param name="languageTag">Language its paragraph declares.</param>
    /// <returns>The height in pixels.</returns>
    private static float BoxHeight(string text, string languageTag) => LayOut(text, languageTag).Size.Y;

    /// <summary>Lay out one run of text and hand back its element.</summary>
    /// <param name="text">Text to lay out.</param>
    /// <param name="languageTag">Language its paragraph declares.</param>
    /// <returns>The laid-out element.</returns>
    private static LayoutElement LayOut(string text, string languageTag)
    {
        var element = new DrawElement
        {
            Type = DrawElement.ElementType.Text,
            Text = text,
            Font = ThemeDB.FallbackFont,
            FontSize = 16,
            Color = new Color(0.1f, 0.1f, 0.1f),
            ParagraphSettings = new ParagraphSettings { LanguageTag = languageTag },
        };

        DrawElement[] elements = [element];

        using var engine = new TypographyEngine(new TypographySettings
        {
            MaxWidth = 200f,
            LanguageTag = languageTag,
            FirstLineIndent = 0,
            Alignment = TextAlignment.Left,
        });

        engine.PrepareAndLayout(elements, out _);

        return engine.GetLayoutElements(elements)[0];
    }
}
