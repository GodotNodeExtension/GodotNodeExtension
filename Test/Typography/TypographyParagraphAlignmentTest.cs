namespace GodotNodeExtension.Tests.Typography;

using System.Collections.Generic;
using GdUnit4;
using Godot;
using GodotNodeExtension.Component.Typography.Core;
using GodotNodeExtension.Component.Typography.Core.Model;
using static GdUnit4.Assertions;

/// <summary>
/// A paragraph's own alignment: a heading can be centred while the body around it is justified, because alignment is a
/// paragraph's setting and not the document's.
/// <para>
/// The document-level value is the default and a paragraph may state its own - which is what a title in a text needs,
/// and what a sample or a document made of blocks (a heading, a clause, an example) relies on. The cases read the
/// geometry the layout publishes: centred lines sit at the middle of their span, and the last line of a centred block
/// moves with them rather than staying left.
/// </para>
/// </summary>
[TestSuite]
[RequireGodotRuntime]
public class TypographyParagraphAlignmentTest
{
    private const float MaxWidth = 200f;

    /// <summary>
    /// A heading paragraph centred while its neighbours are justified: the centred one starts at the middle of its
    /// span, the others at its left edge.
    /// </summary>
    [TestCase]
    public void AParagraphMayCentreItselfWhileTheDocumentJustifies()
    {
        foreach (WritingMode mode in new[] { WritingMode.HorizontalTb, WritingMode.VerticalRl })
        {
            List<LayoutLine> lines = LayOut(mode);

            AssertThat(lines.Count).OverrideFailureMessage(
                $"{mode}: the fixture produced {lines.Count} line(s), so nothing about alignment is being checked")
                .IsGreater(2);

            // The heading is its own paragraph and is centred: its line's content sits at the middle of the span.
            LayoutLine heading = lines[0];

            AssertThat(heading.Elements.Count).OverrideFailureMessage($"{mode}: the heading is not on one line")
                .IsGreater(0);

            var axes = new LayoutAxes(mode, MaxWidth);
            float headingStart = axes.Inline(heading.Elements[0].Position);
            float headingEnd = axes.Inline(heading.Elements[^1].Position)
                               + axes.Inline(heading.Elements[^1].Size);
            // LineLeft/LineRight are the line's own interval along the inline axis, so they need no mapping.
            float spanStart = heading.LineLeft;
            float spanEnd = heading.LineRight;
            float slack = (spanEnd - spanStart) - (headingEnd - headingStart);

            AssertThat(Mathf.Abs((headingStart - spanStart) - (slack * 0.5f)) < 0.5f).OverrideFailureMessage(
                $"{mode}: the heading starts {headingStart - spanStart:F3}px into a {spanEnd - spanStart:F3}px span "
                + $"while centring it means {slack * 0.5f:F3}px").IsTrue();

            // The justified paragraph that follows starts at the span's left edge.
            LayoutLine body = lines[1];

            AssertThat(Mathf.Abs(axes.Inline(body.Elements[0].Position) - body.LineLeft) < 0.5f)
                .OverrideFailureMessage(
                    $"{mode}: the body paragraph starts {axes.Inline(body.Elements[0].Position):F3} rather than at the "
                    + $"line's own start {body.LineLeft:F3}").IsTrue();
        }
    }

    /// <summary>
    /// The last line of a centred paragraph is centred too: alignment is the paragraph's, not a first-line treatment.
    /// </summary>
    [TestCase]
    public void EveryLineOfACentredParagraphIsCentred()
    {
        DrawElement[] elements =
        [
            Text("居中段落的第一行文字要够长才会折行。", TextAlignment.Center),
        ];

        using var engine = new TypographyEngine(new TypographySettings
        {
            MaxWidth = 120f,
            MaxHeight = 300f,
            LanguageTag = "zh-Hans",
            FirstLineIndent = 0,
            Alignment = TextAlignment.Left,
        });

        List<LayoutLine> lines = engine.PrepareAndLayout(elements, out _);

        AssertThat(lines.Count).OverrideFailureMessage(
            "the paragraph fits on one line, so no line other than the first is being checked").IsGreater(1);

        for (int i = 0; i < lines.Count; i++)
        {
            LayoutLine line = lines[i];
            float contentStart = line.Elements[0].Position.X;
            float contentEnd = line.Elements[^1].Position.X + line.Elements[^1].Size.X;
            float slack = (line.LineRight - line.LineLeft) - (contentEnd - contentStart);

            AssertThat(Mathf.Abs((contentStart - line.LineLeft) - (slack * 0.5f)) < 0.5f).OverrideFailureMessage(
                $"line {i} starts {contentStart - line.LineLeft:F3}px into its span while centring it means "
                + $"{slack * 0.5f:F3}px").IsTrue();
        }
    }

    /// <summary>
    /// A first-line indent is measured in characters of the paragraph it indents, so the heading a document opens
    /// with does not lend its size to the body under it. Reading the document's first run instead indented a 16px
    /// body by two 32px heading characters - which a reader sees as "the indent is two and a half cells".
    /// </summary>
    [TestCase]
    public void AFirstLineIndentUsesTheParagraphsOwnSize()
    {
        DrawElement[] elements =
        [
            Block("标题一行", 32, 0),
            new DrawElement { Type = DrawElement.ElementType.Text, IsParagraphBreak = true, Font = ThemeDB.FallbackFont },
            Block("正文的缩进应当按正文自己的字号算。", 16, 2),
        ];

        using var engine = new TypographyEngine(new TypographySettings
        {
            MaxWidth = 300f,
            LanguageTag = "zh-Hans",
            Alignment = TextAlignment.Left,
        });

        DrawElement[] source = [.. elements];
        List<LayoutLine> lines = engine.PrepareAndLayout(source, out _);
        List<LayoutElement> laidOut = engine.GetLayoutElements(source);
        LayoutElement first = laidOut[^1];
        int firstOfBody = laidOut.Count - "正文的缩进应当按正文自己的字号算。".Length;

        first = laidOut[firstOfBody];

        AssertThat(lines.Count).OverrideFailureMessage($"the fixture produced {lines.Count} line(s)").IsGreater(1);

        AssertThat(Mathf.Abs(first.Position.X - (2f * 16f)) < 0.5f).OverrideFailureMessage(
            $"the body is indented by {first.Position.X:F1}px where two characters of its own 16px size are 32px")
            .IsTrue();
    }

    /// <summary>
    /// A justified line is stretched while the blank fits its gaps: a closing prohibition leaves the line about a
    /// character short, and half a Han character per gap (clreq §6.2.2.4's bound) is room enough to take it.
    /// </summary>
    [TestCase]
    public void AJustifiedLineTakesABlankItsGapsCanHold()
    {
        // Five characters then a ten-digit run that does not fit: the line ends about a character short, and its
        // gaps can hold that much (half a Han character each).
        LayoutLine line = FirstLine(
            "一二三四五 1234567890 后面还有更多文字，用来把这一行撑长一点。", TextAlignment.Justify, 6f * 16f);

        AssertThat(line.Elements.Count).OverrideFailureMessage("the fixture's first line is empty").IsGreater(1);

        float end = line.Elements[^1].Position.X + line.Elements[^1].Size.X;
        float natural = 5f * 16f;

        AssertThat(Mathf.Abs(end - natural) > 0.5f).OverrideFailureMessage(
            $"the first line ends at {end:F3}px, no further than the {natural:F3}px its five characters take, so the "
            + "blank it could not fill with text was not put into its gaps").IsTrue();

        AssertThat(end <= line.LineRight + 0.01f).OverrideFailureMessage(
            $"the first line ends at {end:F3}px, past the {line.LineRight:F3}px the line is allowed").IsTrue();
    }

    /// <summary>
    /// A line whose blank is wider than all of its gaps may take is left ragged rather than pulled apart. The end of
    /// such a line is a Western word that does not fit - Western text - and a Western line is not justified, so the
    /// blank stays at the line end (clreq §6.2.2.4 caps every step at half a Han character).
    /// </summary>
    [TestCase]
    public void ALineWhoseBlankIsWiderThanItsGapsIsLeftRagged()
    {
        // Two characters, then a thirty-digit run that cannot be broken: the line's blank is far wider than the one
        // gap it has (half a Han character, 8px).
        const string Text =
            "中文 123456789012345678901234567890 之后还有更多中文，用来把这一行撑长一点。";

        LayoutLine justified = FirstLine(Text, TextAlignment.Justify, 6f * 16f);
        LayoutLine left = FirstLine(Text, TextAlignment.Left, 6f * 16f);

        AssertThat(justified.Elements.Count).OverrideFailureMessage("the fixture's first line is empty").IsGreater(1);
        AssertThat(justified.Elements.Count).OverrideFailureMessage(
            $"the justified line has {justified.Elements.Count} element(s) and the left-aligned one "
            + $"{left.Elements.Count}").IsEqual(left.Elements.Count);

        for (int i = 0; i < justified.Elements.Count; i++)
        {
            LayoutElement stretched = justified.Elements[i];
            LayoutElement natural = left.Elements[i];

            AssertThat(Mathf.Abs(stretched.Position.X - natural.Position.X) < 0.01f
                       && Mathf.Abs(stretched.Size.X - natural.Size.X) < 0.01f).OverrideFailureMessage(
                $"element {i} of the justified line is at {stretched.Position.X:F3} and {stretched.Size.X:F3}px wide "
                + $"while the same text aligned left is at {natural.Position.X:F3} and {natural.Size.X:F3}px: the "
                + "blank was moved into the gaps").IsTrue();
        }
    }

    /// <summary>
    /// A heading (centred, its own paragraph) followed by a justified body paragraph, in the writing mode given.
    /// </summary>
    /// <param name="mode">Writing mode to lay out in.</param>
    /// <returns>The lines the layout produced.</returns>
    private static List<LayoutLine> LayOut(WritingMode mode)
    {
        DrawElement[] elements =
        [
            Text("标题", TextAlignment.Center),
            new DrawElement { Type = DrawElement.ElementType.Text, IsParagraphBreak = true, Font = ThemeDB.FallbackFont },
            Text("正文一段要够长才会折行，因此这里的文字写得比较长一些。", TextAlignment.Justify),
        ];

        using var engine = new TypographyEngine(new TypographySettings
        {
            MaxWidth = MaxWidth,
            MaxHeight = MaxWidth,
            WritingMode = mode,
            LanguageTag = "zh-Hans",
            FirstLineIndent = 0,
            Alignment = TextAlignment.Justify,
        });

        return engine.PrepareAndLayout(elements, out _);
    }

    /// <summary>The elements of the first line of a one-paragraph document.</summary>
    /// <param name="text">The paragraph's text.</param>
    /// <param name="alignment">Alignment the paragraph asks for.</param>
    /// <param name="maxWidth">Measure to break it against.</param>
    /// <returns>The first line as the layout placed it.</returns>
    private static LayoutLine FirstLine(string text, TextAlignment alignment, float maxWidth)
    {
        DrawElement[] elements = [Block(text, 16, 0, alignment)];

        using var engine = new TypographyEngine(new TypographySettings
        {
            MaxWidth = maxWidth,
            LanguageTag = "zh-Hans",
            Alignment = alignment,
            FirstLineIndent = 0,
        });

        DrawElement[] source = [.. elements];
        List<LayoutLine> lines = engine.PrepareAndLayout(source, out _);

        AssertThat(lines.Count > 0).OverrideFailureMessage("the fixture produced no line").IsTrue();
        return lines[0];
    }

    /// <summary>One text element with a paragraph of its own, at the size and indent the case needs.</summary>
    /// <param name="text">The text.</param>
    /// <param name="fontSize">Size it is set in.</param>
    /// <param name="firstLineIndent">First-line indent in characters.</param>
    /// <param name="alignment">Alignment, or null to leave the paragraph's settings alone.</param>
    /// <returns>The element.</returns>
    private static DrawElement Block(
        string text,
        int fontSize,
        int firstLineIndent,
        TextAlignment? alignment = null) => new()
        {
            Type = DrawElement.ElementType.Text,
            Text = text,
            Font = ThemeDB.FallbackFont,
            FontSize = fontSize,
            Color = new Color(0.1f, 0.1f, 0.1f),
            ParagraphSettings = new ParagraphSettings
            {
                Alignment = alignment,
                FirstLineIndent = firstLineIndent,
            },
        };

    /// <summary>One text element carrying its own paragraph alignment.</summary>
    /// <param name="text">The text.</param>
    /// <param name="alignment">Alignment this paragraph asks for.</param>
    /// <returns>The element.</returns>
    private static DrawElement Text(string text, TextAlignment alignment) => new()
    {
        Type = DrawElement.ElementType.Text,
        Text = text,
        Font = ThemeDB.FallbackFont,
        FontSize = 16,
        Color = new Color(0.1f, 0.1f, 0.1f),
        ParagraphSettings = new ParagraphSettings { Alignment = alignment },
    };
}
