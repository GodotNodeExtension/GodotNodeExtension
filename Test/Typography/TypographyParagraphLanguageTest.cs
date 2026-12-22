namespace GodotNodeExtension.Tests.Typography;

using System;
using System.Collections.Generic;
using System.Linq;
using GdUnit4;
using Godot;
using GodotNodeExtension.Component.Typography.Core;
using GodotNodeExtension.Component.Typography.Core.Model;
using GodotNodeExtension.Component.Typography.Languages;
using SkiaSharp;
using static GdUnit4.Assertions;

/// <summary>
/// Specification for paragraph-level language arbitration: a paragraph may name its own language, and that
/// language's rule set governs it while the request keeps the geometry.
/// <para>
/// This is the layer the three scopes of the model were missing: the request owned the language, so a Chinese
/// document quoting a block of English had to choose one convention for both. The cases below pin what changes per
/// paragraph — the boundary rules and the script-spacing switch — and what does not: an explicit request override
/// still wins, and the paragraph never gets its own box.
/// </para>
/// </summary>
[TestSuite]
[RequireGodotRuntime]
public class TypographyParagraphLanguageTest
{
    /// <summary>
    /// The middle paragraph is English, so its breaks come from the Unicode algorithm while the Chinese
    /// paragraphs keep their prohibition tailoring.
    /// </summary>
    [TestCase]
    public void ParagraphsChooseTheirOwnBoundaryRules()
    {
        PreparedContent prepared = Prepare();
        var typography = LanguageProfileRegistry.Shared.Resolve(SwitchRequest());

        List<Boundary> boundaries = BoundaryBuilder.Build(
            prepared, typography, PerParagraph(SwitchRequest(), prepared));

        AssertThat(ParagraphUsesUnicodeRule(boundaries, prepared, 1)).OverrideFailureMessage(
            "the English paragraph must break by UAX #14").IsTrue();
        AssertThat(ParagraphUsesUnicodeRule(boundaries, prepared, 0)).OverrideFailureMessage(
            "the Chinese paragraph must keep its prohibition tailoring").IsFalse();
        AssertThat(ParagraphUsesUnicodeRule(boundaries, prepared, 2)).IsFalse();
    }

    /// <summary>
    /// The CJK/Latin gap follows the same rule: the Chinese paragraphs insert it, the English one does not.
    /// </summary>
    [TestCase]
    public void ParagraphsChooseTheirOwnScriptSpacing()
    {
        PreparedContent prepared = Prepare();
        var typography = LanguageProfileRegistry.Shared.Resolve(SwitchRequest());

        List<Boundary> boundaries = BoundaryBuilder.Build(
            prepared, typography, PerParagraph(SwitchRequest(), prepared));

        float chineseGap = WidestGapInParagraph(boundaries, prepared, 0);
        float englishGap = WidestGapInParagraph(boundaries, prepared, 1);

        AssertThat(chineseGap > 0f).OverrideFailureMessage(
            "the Chinese paragraph inserts a CJK/Latin gap").IsTrue();
        AssertThat(englishGap).OverrideFailureMessage(
            "the English paragraph must not insert a CJK/Latin gap").IsEqual(0f);
    }

    /// <summary>
    /// The punctuation style follows the paragraph's own language: a paragraph that declares Traditional Chinese gets
    /// the Hong Kong and Taiwan style, with the marks centred in their box, while the Simplified Chinese around it
    /// keeps the mainland style — the marks against the lower left, which is what the face draws.
    /// <para>
    /// clreq names both styles. Which one a face draws is its own design, so a document that needs the other one gets
    /// the wrong mark unless the engine moves it: the ink is moved inside the glyph's advance box, which leaves every
    /// measured advance - and therefore the layout - exactly as it was.
    /// </para>
    /// </summary>
    [TestCase]
    public void ParagraphsChooseTheirOwnPunctuationStyle()
    {
        DrawElement[] elements =
        [
            Text("简体，。", new ParagraphSettings { LanguageTag = "zh-Hans" }),
            Break(),
            Text("繁體，。", new ParagraphSettings { LanguageTag = "zh-Hant" }),
        ];

        using var engine = new TypographyEngine(new TypographySettings
        {
            MaxWidth = 240f,
            LanguageTag = "zh-Hans",
            FirstLineIndent = 0,
            Alignment = TextAlignment.Left,
        });

        engine.PrepareAndLayout(elements, out _);
        List<LayoutElement> laidOut = engine.GetLayoutElements(elements);

        float simplified = MarkInkCentre(laidOut, 0);
        float traditional = MarkInkCentre(laidOut, 2);

        AssertThat(simplified >= 0f && traditional >= 0f).OverrideFailureMessage(
            "the fixture laid no comma out, so this case checks nothing").IsTrue();

        AssertThat(simplified < 0.4f).OverrideFailureMessage(
            $"the Simplified Chinese mark's ink is centred at {simplified:P0} of its box, so the mainland style is "
            + "no longer the one drawn by the face").IsTrue();

        AssertThat(Math.Abs(traditional - 0.5f) < 0.02f).OverrideFailureMessage(
            $"the Traditional Chinese mark's ink is centred at {traditional:P0} of its box instead of the middle, so "
            + "the paragraph's language did not choose the centred style").IsTrue();
    }

    /// <summary>
    /// Where the ink of the first comma of one source element sits along its own box, as a fraction of the advance.
    /// </summary>
    /// <param name="elements">Laid-out elements.</param>
    /// <param name="sourceIndex">Source element to look in.</param>
    /// <returns>The fraction, or -1 when no comma was laid out.</returns>
    private static float MarkInkCentre(List<LayoutElement> elements, int sourceIndex)
    {
        foreach (LayoutElement element in elements)
        {
            if (element.SourceIndex != sourceIndex
                || element.Text != "\uFF0C"
                || element.GlyphRun is not { Glyphs.Length: > 0 } run)
                continue;

            Glyph glyph = run.Glyphs[0];

            if (!FontCatalog.Shared.TryGetTypeface(glyph.FontId, out SKTypeface? face) || face is null
                || glyph.Id > ushort.MaxValue)
                continue;

            using var font = new SKFont(face, run.FontSize);
            using SKPath? path = font.GetGlyphPath((ushort)glyph.Id);

            if (path is null)
                continue;

            SKRect bounds = path.Bounds;

            return (glyph.OffsetX + ((bounds.Left + bounds.Right) * 0.5f)) / glyph.Advance;
        }

        return -1f;
    }

    /// <summary>
    /// The language of a run of text is settled in three scopes, innermost first: what the element declares, what its
    /// own characters say, and the paragraph - which itself falls back to the request.
    /// <para>
    /// This is the layer a mixed-language document needs: a Japanese phrase inside a Chinese paragraph keeps the
    /// Chinese conventions everywhere the paragraph is silent, and the Japanese ones for its own text - the boundary
    /// records where that turns over, because a boundary is where the context changes.
    /// </para>
    /// </summary>
    [TestCase]
    public void ARunOfTextSettlesItsLanguageInnermostFirst()
    {
        DrawElement[] elements =
        [
            Text("漢字", new ParagraphSettings { LanguageTag = "zh-Hans" }),
            Text("かな", new ParagraphSettings { LanguageTag = "zh-Hans" }),
            Text("汉字", new ParagraphSettings { LanguageTag = "zh-Hans" }),
            Text("latin", new ParagraphSettings { LanguageTag = "zh-Hans" }, "ja"),
        ];

        using var engine = new TypographyEngine(new TypographySettings
        {
            MaxWidth = 240f,
            LanguageTag = "zh-Hans",
            FirstLineIndent = 0,
            Alignment = TextAlignment.Left,
        });

        PreparedContent prepared = engine.Prepare(elements);

        // The Han runs say nothing by themselves, so they keep the paragraph's language and are not marked as
        // inferred; only the kana run is read for what it is.
        AssertThat(LanguageOfNth(prepared, 0)).OverrideFailureMessage(
            "a Han run no longer keeps its paragraph's language").IsEqual("zh-Hans");
        AssertThat(LanguageOfNth(prepared, 1)).OverrideFailureMessage(
            "a kana run in a Chinese paragraph is not read as Japanese").IsEqual("ja");
        AssertThat(LanguageOfNth(prepared, 2)).OverrideFailureMessage(
            "a Han run after the kana one inherited the kana language").IsEqual("zh-Hans");

        // An element that declares its own language is never second-guessed, whatever its characters look like.
        AssertThat(LanguageOfNth(prepared, 3)).OverrideFailureMessage(
            "an explicitly marked run did not keep its language").IsEqual("ja");

        // The boundary carries the same answer, and says where it came from: a boundary is where the context changes.
        List<Boundary> boundaries = BoundaryBuilder.Build(
            prepared,
            LanguageProfileRegistry.Shared.Resolve(new TypographySettings { LanguageTag = "zh-Hans" }),
            null);

        Boundary kana = boundaries.First(b => b.Language == "ja");

        AssertThat(kana.LanguageInferred).OverrideFailureMessage(
            "the Japanese boundary does not say that its language was inferred from the characters").IsTrue();

        Boundary marked = boundaries.First(b => b.Language == "ja" && !b.LanguageInferred);

        AssertThat(marked.LanguageInferred).IsFalse();

        // And the run is laid out by its own language, not the paragraph's: in a Traditional Chinese paragraph the
        // annotation of a Han run is a column beside its character (clreq §5.5.3.1), while the annotation of a kana
        // run - read as Japanese, which sets it along the line above the character (jlreq §3.3.1) - is not.
        DrawElement[] annotated =
        [
            Text("漢字", new ParagraphSettings { LanguageTag = "zh-Hant" }, language: null) with
            {
                Ruby = new RubySpec { Text = "かんじ", Distribution = RubyDistribution.Mono },
            },
            Text("かな", new ParagraphSettings { LanguageTag = "zh-Hant" }) with
            {
                Ruby = new RubySpec { Text = "かな", Distribution = RubyDistribution.Mono },
            },
        ];

        using var layoutEngine = new TypographyEngine(new TypographySettings
        {
            MaxWidth = 240f,
            LanguageTag = "zh-Hant",
            FirstLineIndent = 0,
            Alignment = TextAlignment.Left,
        });

        layoutEngine.PrepareAndLayout(annotated, out _);

        RubyOrientation inHanRun = RubyOrientation.Horizontal;
        RubyOrientation inKanaRun = RubyOrientation.Vertical;

        foreach (LayoutElement element in layoutEngine.GetLayoutElements(annotated))
        {
            if (element.Ruby is not { } annotation)
                continue;

            if (element.SourceIndex == 0)
                inHanRun = annotation.Orientation;
            else if (element.SourceIndex == 1)
                inKanaRun = annotation.Orientation;
        }

        AssertThat(inHanRun).OverrideFailureMessage(
            $"the Han run's annotation is {inHanRun}, so the Traditional Chinese paragraph's column style is gone")
            .IsEqual(RubyOrientation.Vertical);

        AssertThat(inKanaRun).OverrideFailureMessage(
            $"the kana run's annotation is {inKanaRun}: the run was not laid out by the Japanese conventions its own "
            + "characters announce").IsEqual(RubyOrientation.Horizontal);
    }

    /// <summary>Language of the first text segment of one source element.</summary>
    /// <param name="prepared">Prepared content.</param>
    /// <param name="sourceIndex">Source element to read.</param>
    /// <returns>The segment's language, or null.</returns>
    private static string? LanguageOfNth(PreparedContent prepared, int sourceIndex)
    {
        foreach (TextSegment segment in prepared.Segments)
        {
            if (segment.SourceIndex == sourceIndex && !string.IsNullOrEmpty(segment.Text))
                return segment.LanguageTag;
        }

        return null;
    }

    /// <summary>Text with an explicit language of its own, or the paragraph's when none is given.</summary>
    /// <param name="text">The text.</param>
    /// <param name="paragraph">Paragraph settings it belongs to.</param>
    /// <param name="language">Language this element declares, or null to leave it to the engine.</param>
    /// <returns>The element.</returns>
    private static DrawElement Text(string text, ParagraphSettings? paragraph, string? language = null) => new()
    {
        Type = DrawElement.ElementType.Text,
        Text = text,
        Font = ThemeDB.FallbackFont,
        FontSize = 16,
        Color = new Color(0.1f, 0.1f, 0.1f),
        ParagraphSettings = paragraph,
        LanguageTag = language,
    };

    /// <summary>
    /// An explicit request override survives a paragraph's own language: the caller asked for that value, and a
    /// paragraph naming a language does not silently undo it.
    /// </summary>
    [TestCase]
    public void RequestOverridesSurviveAParagraphLanguage()
    {
        TypographySettings settings = SwitchRequest();
        settings.EnableCjkLatinSpacing = true; // explicit, applies to every paragraph

        PreparedContent prepared = Prepare();
        var typography = LanguageProfileRegistry.Shared.Resolve(settings);

        List<Boundary> boundaries = BoundaryBuilder.Build(
            prepared, typography, PerParagraph(settings, prepared));

        AssertThat(WidestGapInParagraph(boundaries, prepared, 1) > 0f).OverrideFailureMessage(
            "an explicit request value must still apply to the English paragraph").IsTrue();
    }

    /// <summary>
    /// The compile-phase cache must notice a paragraph switching language, or a relayout would reuse decisions made
    /// for a different convention.
    /// </summary>
    [TestCase]
    public void SwitchingAParagraphLanguageRebuildsTheBoundaries()
    {
        TypographySettings settings = SwitchRequest();
        var elements = Elements(languageOfSecondParagraph: null);

        using var engine = new TypographyEngine(settings);
        engine.PrepareAndLayout(Clone(elements), out _);
        IReadOnlyList<Boundary> first = engine.LastBoundaries;

        // Same request, same text, but the second paragraph now names English.
        engine.Reset();
        engine.Settings = settings;
        engine.PrepareAndLayout(Elements(languageOfSecondParagraph: "en"), out _);
        IReadOnlyList<Boundary> second = engine.LastBoundaries;

        AssertThat(ReferenceEquals(first, second)).OverrideFailureMessage(
            "the boundaries must be rebuilt when a paragraph switches language").IsFalse();

        foreach (Boundary boundary in first)
        {
            AssertThat(boundary.Reason.EndsWith(":UAX14", System.StringComparison.Ordinal)).IsFalse();
        }

        bool anyUnicode = false;

        foreach (Boundary boundary in second)
        {
            if (boundary.Reason.EndsWith(":UAX14", System.StringComparison.Ordinal))
                anyUnicode = true;
        }

        AssertThat(anyUnicode).OverrideFailureMessage(
            "the rebuilt boundaries must use the rule the paragraph named").IsTrue();
    }

    /// <summary>
    /// Every segment carries the language of its paragraph. The segment needs it because shaping comes before
    /// paragraph-level resolution: a shaper that does not know the language cannot ask a font for that
    /// language's forms, and display forms are chosen in the same phase.
    /// </summary>
    [TestCase]
    public void SegmentsCarryTheLanguageOfTheirParagraph()
    {
        using var preparer = new ContentPreparer();
        PreparedContent prepared = preparer.Prepare(Elements(languageOfSecondParagraph: "en"));

        var languageOfParagraph = new Dictionary<int, string?>();

        foreach (TextSegment segment in prepared.Segments)
        {
            if (!languageOfParagraph.ContainsKey(segment.ParagraphIndex))
                languageOfParagraph[segment.ParagraphIndex] = segment.LanguageTag;

            // Empty stands for "no language": the assertion compares tags, and null is not a tag.
            string expected = languageOfParagraph[segment.ParagraphIndex] ?? string.Empty;

            AssertThat(segment.LanguageTag ?? string.Empty).OverrideFailureMessage(
                    $"a segment of paragraph {segment.ParagraphIndex} carries that paragraph's language")
                .IsEqual(expected);
        }

        AssertThat(languageOfParagraph[1]).IsEqual("en");
        AssertThat((object?)languageOfParagraph[0]).IsNull();
    }

    // ── Helpers ──

    /// <summary>A Chinese request with a middle paragraph that names English.</summary>
    private static TypographySettings SwitchRequest() => new()
    {
        MaxWidth = 200f,
        LanguageTag = "zh-Hans",
    };

    private static ResolvedTypography[] PerParagraph(
        TypographySettings settings,
        PreparedContent prepared)
    {
        var resolved = new ResolvedTypography[prepared.Paragraphs.Count];

        for (int i = 0; i < prepared.Paragraphs.Count; i++)
            resolved[i] = LanguageProfileRegistry.Shared.Resolve(settings, prepared.Paragraphs[i].Settings);

        return resolved;
    }

    private static PreparedContent Prepare()
    {
        using var preparer = new ContentPreparer();
        return preparer.Prepare(Elements(languageOfSecondParagraph: "en"));
    }

    private static DrawElement[] Elements(string? languageOfSecondParagraph) =>
    [
        Text("中文第一段，包含Latin词。", null),
        Break(),
        // No space between the Latin word and the Chinese one: that adjacency is what the script-spacing rule is
        // about, and a space would hide it.
        Text("English paragraph with CJK中文mixed in.",
            languageOfSecondParagraph is null ? null : new ParagraphSettings { LanguageTag = languageOfSecondParagraph }),
        Break(),
        Text("中文第三段，也包含Latin词。", null),
    ];

    private static DrawElement[] Clone(DrawElement[] source) => source;

    private static DrawElement Break() => new()
    {
        Type = DrawElement.ElementType.Text,
        Font = ThemeDB.FallbackFont,
        FontSize = 16,
        IsParagraphBreak = true,
    };

    private static bool ParagraphUsesUnicodeRule(
        List<Boundary> boundaries,
        PreparedContent prepared,
        int paragraphIndex)
    {
        for (int i = 0; i + 1 < prepared.Segments.Count; i++)
        {
            if (prepared.Segments[i].ParagraphIndex != paragraphIndex)
                continue;

            if (boundaries[i].Reason.EndsWith(":UAX14", System.StringComparison.Ordinal))
                return true;
        }

        return false;
    }

    private static float WidestGapInParagraph(
        List<Boundary> boundaries,
        PreparedContent prepared,
        int paragraphIndex)
    {
        float widest = 0f;

        for (int i = 0; i + 1 < prepared.Segments.Count; i++)
        {
            if (prepared.Segments[i].ParagraphIndex != paragraphIndex)
                continue;

            if (boundaries[i].BaseSpacing > widest)
                widest = boundaries[i].BaseSpacing;
        }

        return widest;
    }
}
