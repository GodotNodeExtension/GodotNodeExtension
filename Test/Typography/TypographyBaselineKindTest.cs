namespace GodotNodeExtension.Tests.Typography;

using System.Collections.Generic;
using GdUnit4;
using Godot;
using GodotNodeExtension.Component.Typography.Core;
using GodotNodeExtension.Component.Typography.Core.Model;
using static GdUnit4.Assertions;

/// <summary>
/// Which of an element's own baselines sits on the line's baseline, as the caller asks for it.
/// <para>
/// A line has one baseline and everything on it refers to that one. Which line of its own box an element brings to it
/// is a property of the element (and, when it states none, of its paragraph, and then of the request), so a document
/// can line up what its scripts want lined up: Han on the square bottom of its character, Latin on the letters' seat,
/// an image on the edge its author means. The cases read the geometry the layout publishes, which is what a renderer
/// draws from and what a caller can check without rendering.
/// </para>
/// </summary>
[TestSuite]
[RequireGodotRuntime]
public class TypographyBaselineKindTest
{
    private const float FontSize = 16f;

    /// <summary>The default is the letters' seat, and asking for it changes nothing.</summary>
    [TestCase]
    public void TheDefaultIsTheAlphabeticBaseline()
    {
        (float defaultTop, float defaultHeight) = LayOutLine(null);
        (float alphabeticTop, float alphabeticHeight) = LayOutLine(BaselineKind.Alphabetic);

        AssertThat(alphabeticTop).IsEqual(defaultTop);
        AssertThat(alphabeticHeight).IsEqual(defaultHeight);
    }

    /// <summary>
    /// A Han paragraph that puts its square bottom on the line's baseline sits lower in its line by exactly the box'
    /// descent: the line still holds the box, but the line's own baseline has moved down its height.
    /// </summary>
    [TestCase]
    public void TheIdeographicBaselineIsTheBoxsLowerEdge()
    {
        DrawElement[] alphabetic = [Text("字", language: "zh-Hant")];

        using var engine = new TypographyEngine(new TypographySettings
        {
            MaxWidth = 200f,
            LanguageTag = "zh-Hant",
            FirstLineIndent = 0,
            Alignment = TextAlignment.Left,
        });

        List<LayoutLine> baselineLines = engine.PrepareAndLayout(alphabetic, out _);
        LayoutElement baselineElement = engine.GetLayoutElements(alphabetic)[0];

        // The box is the face's ascent plus descent, and on the letters' seat the baseline sits one ascent below the
        // box' top: both are readable from the geometry the layout publishes.
        float ascent = baselineElement.BaselineY - baselineElement.Position.Y;
        float descent = baselineElement.Size.Y - ascent;

        DrawElement[] ideographic = [Text("字", language: "zh-Hant", baseline: BaselineKind.Ideographic)];
        List<LayoutLine> ideographicLines = engine.PrepareAndLayout(ideographic, out _);
        LayoutElement ideographicElement = engine.GetLayoutElements(ideographic)[0];

        AssertThat(descent > 0f).OverrideFailureMessage(
            "the fixture's face reports no descent, so this case cannot tell the two baselines apart").IsTrue();

        // The element's own distance from its box top to the baseline grew by the descent: what used to be below the
        // line's baseline is now on it, so the glyphs moved down by that much.
        AssertThat(Mathf.Abs((ideographicElement.BaselineY - baselineElement.BaselineY) - descent) < 0.01f)
            .OverrideFailureMessage(
                $"the baseline moved by {ideographicElement.BaselineY - baselineElement.BaselineY:F3}px instead of the "
                + $"{descent:F3}px of descent the case computes").IsTrue();

        AssertThat(Mathf.Abs(ideographicLines[0].Height - baselineLines[0].Height) < 0.01f).OverrideFailureMessage(
            $"the line height changed from {baselineLines[0].Height:F3} to {ideographicLines[0].Height:F3}: the same "
            + "box is being held, only the line inside it moved").IsTrue();
    }

    /// <summary>
    /// The request, a paragraph and an element each state a baseline, and the innermost one that speaks wins.
    /// </summary>
    [TestCase]
    public void TheInnermostBaselineThatSpeaksWins()
    {
        // Three different kinds, so each level's answer is a different number: the letters' seat, the square bottom,
        // and the head line.
        float fromRequest = LayOutCentred(null, null, BaselineKind.Alphabetic);
        float fromParagraph = LayOutCentred(null, BaselineKind.Ideographic, BaselineKind.Alphabetic);
        float fromElement = LayOutCentred(BaselineKind.Hanging, BaselineKind.Ideographic, BaselineKind.Alphabetic);

        AssertThat(Mathf.Abs(fromRequest - fromParagraph) > 0.5f).OverrideFailureMessage(
            $"the paragraph's baseline ({fromParagraph:F3}) is the same as the request's ({fromRequest:F3}), so the "
            + "paragraph-level statement was ignored").IsTrue();

        AssertThat(Mathf.Abs(fromParagraph - fromElement) > 0.5f).OverrideFailureMessage(
            $"the element's own baseline ({fromElement:F3}) is the same as the paragraph's ({fromParagraph:F3}), so "
            + "the element-level statement was ignored").IsTrue();

        AssertThat(Mathf.Abs(fromElement) < 0.01f).OverrideFailureMessage(
            $"a head-line baseline sits {fromElement:F3}px below the box' top; it is the box' top itself").IsTrue();
    }

    /// <summary>
    /// An object can be put on the Han characters' square bottom while the text keeps the letters' seat: the two
    /// baselines are one descent apart, and that is exactly how much the object moves.
    /// </summary>
    [TestCase]
    public void AnObjectCanStandOnTheSquareBottomWhileTheTextKeepsItsSeat()
    {
        // The object keeps its own seat (its lower edge on the line's baseline) in both layouts; what the case moves
        // is the text's own baseline, and with it the line the object is placed against.
        DrawElement[] withSeat = [Text("字"), Object(BaselineKind.Alphabetic)];
        DrawElement[] onSquareBottom =
        [
            Text("字", baseline: BaselineKind.Ideographic),
            Object(BaselineKind.Alphabetic),
        ];

        using var engine = new TypographyEngine(new TypographySettings
        {
            MaxWidth = 200f,
            LanguageTag = "zh-Hans",
            FirstLineIndent = 0,
            Alignment = TextAlignment.Left,
        });

        engine.PrepareAndLayout(withSeat, out _);
        List<LayoutElement> seatElements = engine.GetLayoutElements(withSeat);

        engine.PrepareAndLayout(onSquareBottom, out _);
        List<LayoutElement> squareElements = engine.GetLayoutElements(onSquareBottom);

        // On the letters' seat the object's lower edge is on the text's baseline; when the text moves to its square
        // bottom, the object follows that line down by exactly the text's descent.
        LayoutElement seatText = seatElements[0];
        float ascent = seatText.BaselineY - seatText.Position.Y;
        float descent = seatText.Size.Y - ascent;

        AssertThat(Mathf.Abs((seatElements[1].Position.Y + seatElements[1].Size.Y) - seatText.BaselineY) < 0.01f)
            .OverrideFailureMessage(
                "an object on the letters' seat does not end on the text's baseline").IsTrue();

        float moved = squareElements[1].Position.Y - seatElements[1].Position.Y;

        AssertThat(descent > 0f).OverrideFailureMessage(
            "the fixture's face reports no descent, so this case cannot tell the two baselines apart").IsTrue();

        AssertThat(Mathf.Abs(moved - descent) < 0.01f).OverrideFailureMessage(
            $"the object moved {moved:F3}px when the text moved to its square bottom, while the text's descent is "
            + $"{descent:F3}px").IsTrue();
    }

    /// <summary>Lay out one line of Han text and report its top and the line height.</summary>
    /// <param name="baseline">Baseline the text asks for, or null for the default.</param>
    /// <returns>The element's top coordinate and the line's height.</returns>
    private static (float Top, float Height) LayOutLine(BaselineKind? baseline)
    {
        DrawElement[] elements = [Text("字", baseline: baseline)];

        using var engine = new TypographyEngine(new TypographySettings
        {
            MaxWidth = 200f,
            LanguageTag = "zh-Hant",
            FirstLineIndent = 0,
            Alignment = TextAlignment.Left,
        });

        List<LayoutLine> lines = engine.PrepareAndLayout(elements, out _);

        return (engine.GetLayoutElements(elements)[0].Position.Y, lines[0].Height);
    }

    /// <summary>Lay out one Han character with the given baselines in force, and report its top coordinate.</summary>
    /// <param name="elementBaseline">Baseline on the element, or null.</param>
    /// <param name="paragraphBaseline">Baseline on the paragraph, or null.</param>
    /// <param name="requestBaseline">Baseline on the request.</param>
    /// <returns>The element's top coordinate.</returns>
    private static float LayOutCentred(
        BaselineKind? elementBaseline, BaselineKind? paragraphBaseline, BaselineKind requestBaseline)
    {
        var element = new DrawElement
        {
            Type = DrawElement.ElementType.Text,
            Text = "字",
            Font = ThemeDB.FallbackFont,
            FontSize = (int)FontSize,
            Color = new Color(0.1f, 0.1f, 0.1f),
            Baseline = elementBaseline,
            ParagraphSettings = paragraphBaseline is { } kind
                ? new ParagraphSettings { Baseline = kind }
                : null,
        };

        DrawElement[] elements = [element];

        using var engine = new TypographyEngine(new TypographySettings
        {
            MaxWidth = 200f,
            LanguageTag = "zh-Hant",
            FirstLineIndent = 0,
            Alignment = TextAlignment.Left,
            Baseline = requestBaseline,
        });

        engine.PrepareAndLayout(elements, out _);

        LayoutElement laidOut = engine.GetLayoutElements(elements)[0];

        // Which of the element's own baselines is on the line's is visible as how far the baseline sits below the box'
        // top: the letters' seat an ascent down, the square bottom a whole box down, the head line at the top.
        return laidOut.BaselineY - laidOut.Position.Y;
    }

    /// <summary>One Han character, with the language and baseline the case asks for.</summary>
    /// <param name="text">The character.</param>
    /// <param name="language">Language its paragraph declares.</param>
    /// <param name="baseline">Baseline it asks for, or null for the default.</param>
    /// <returns>The element.</returns>
    private static DrawElement Text(string text, string language = "zh-Hans", BaselineKind? baseline = null) => new()
    {
        Type = DrawElement.ElementType.Text,
        Text = text,
        Font = ThemeDB.FallbackFont,
        FontSize = (int)FontSize,
        Color = new Color(0.1f, 0.1f, 0.1f),
        Baseline = baseline,
        ParagraphSettings = new ParagraphSettings { LanguageTag = language },
    };

    /// <summary>One inline object of a fixed height, on the baseline the case asks for.</summary>
    /// <param name="baseline">Which of its own baselines stands on the line's.</param>
    /// <returns>The element.</returns>
    private static DrawElement Object(BaselineKind baseline) => new()
    {
        Type = DrawElement.ElementType.Image,
        Size = new Vector2(16f, 16f),
        Font = ThemeDB.FallbackFont,
        FontSize = (int)FontSize,
        Color = new Color(0.1f, 0.1f, 0.1f),
        Baseline = baseline,
    };
}
