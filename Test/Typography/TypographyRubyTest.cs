namespace GodotNodeExtension.Tests.Typography;

using System;
using System.Collections.Generic;
using GdUnit4;
using Godot;
using GodotNodeExtension.Component.Typography.Core;
using GodotNodeExtension.Component.Typography.Core.Model;
using GodotNodeExtension.Component.Typography.Languages;
using SkiaSharp;
using static GdUnit4.Assertions;

/// <summary>
/// Specification for ruby as a laid-out annotation rather than a decorated string.
/// <para>
/// The properties that make it part of layout are the ones asserted here: an annotation reserves room without
/// changing the base text's own width or source range, it is kept with its base when a line breaks, and a
/// convention that does not reserve room (Japanese puts ruby between the lines) changes nothing about the line
/// height. The distribution the engine cannot do yet fails loudly instead of quietly producing something else.
/// </para>
/// </summary>
[TestSuite]
[RequireGodotRuntime]
public class TypographyRubyTest
{
    /// <summary>A Chinese annotation reserves room above the text box and moves the baselines down with it.</summary>
    [TestCase]
    public void AnAnnotationReservesRoomAndMovesTheWholeLineDown()
    {
        LayoutResult withRuby = LayOut(Ruby("振り仮名", RubyDistribution.Mono), "zh-Hans");
        LayoutResult without = LayOut(null, "zh-Hans");

        AssertThat(withRuby.LineHeight > without.LineHeight).OverrideFailureMessage(
            $"the annotated line is {withRuby.LineHeight:F3}px and the plain one {without.LineHeight:F3}px").IsTrue();

        // Every element on the line shares the one baseline, so all of them moved down by the reserve.
        float shift = withRuby.FirstTextBaseline - without.FirstTextBaseline;
        AssertThat(Math.Abs(shift - (withRuby.LineHeight - without.LineHeight)) < 0.01f).OverrideFailureMessage(
            $"baseline moved {shift:F3}px but the line grew {withRuby.LineHeight - without.LineHeight:F3}px").IsTrue();
    }

    /// <summary>
    /// A long annotation at the line's start or end is not drawn outside the area: the line gives way for the
    /// overhang (jlreq §3.3.9's first method - the annotation's start lines up with the line head, and the line ends
    /// early enough to leave room at its end). The annotation is otherwise centred on the run it annotates.
    /// </summary>
    [TestCase]
    public void AGroupAnnotationWiderThanItsRunStaysInsideTheLine()
    {
        LayoutResult layout = LayOut(Ruby("東京", RubyDistribution.Group), "ja");

        LayoutElement first = layout.Elements[0];
        RubyAnnotation ruby = first.Ruby!.Value;

        AssertThat(ruby.Width > first.Size.X).OverrideFailureMessage(
            $"the annotation is {ruby.Width:F3}px and the character {first.Size.X:F3}px, so this case does not "
            + "exercise an overhanging annotation").IsTrue();

        // A group annotation at the line's start is laid out spread: jlreq §3.3.9's second method puts the base
        // text's start at the line's start and changes the annotation's relation to it, and JIS X 4051 states the
        // distribution as one gap between the base characters plus one after the run, all of them equal. The gap sits
        // in each character's own box, so the glyphs stay their own width and the boxes tile the annotation.
        LayoutElement second = layout.Elements[1];
        float firstGlyphs = first.GlyphRun?.Width ?? first.Size.X;
        float secondGlyphs = second.GlyphRun?.Width ?? second.Size.X;
        float inner = second.Position.X - (first.Position.X + firstGlyphs);
        float tail = (ruby.X + ruby.Width) - (second.Position.X + secondGlyphs);

        AssertThat(Math.Abs(ruby.X - first.Position.X) < 0.01f).OverrideFailureMessage(
            $"the annotation starts at {ruby.X:F3} while the run it annotates starts at {first.Position.X:F3}: the "
            + "annotation's start belongs with the run's own start").IsTrue();

        AssertThat(ruby.X >= -0.01f).OverrideFailureMessage(
            $"the annotation starts at {ruby.X:F3}, before the line's own start, so it is drawn outside the line")
            .IsTrue();

        AssertThat(inner > 0.01f && tail > 0.01f).OverrideFailureMessage(
            $"the run's characters are {inner:F3}px apart and the gap after the run is {tail:F3}px, so the run is "
            + "not laid out spread").IsTrue();

        AssertThat(Math.Abs(inner - tail) < 0.01f).OverrideFailureMessage(
            $"the gap between the characters is {inner:F3}px and the gap after the run {tail:F3}px: the convention "
            + "asks for the two to be equal (JIS X 4051)").IsTrue();

        AssertThat(Math.Abs((tail + second.Position.X + secondGlyphs - first.Position.X) - ruby.Width) < 0.01f)
            .OverrideFailureMessage(
                $"the run and its gaps span {tail + second.Position.X + secondGlyphs - first.Position.X:F3}px while "
                + $"the annotation is {ruby.Width:F3}px wide").IsTrue();
    }

    /// <summary>
    /// An annotation too wide for the line never leaves the area: the line gives way at its head, so the
    /// annotation's own start lines up with the line head and the run it annotates is pushed in by the overhang
    /// (jlreq §3.3.9's first method, Figure 141). This covers the case the line cannot reserve room for - an
    /// annotation wider than the line itself - where spreading cannot help either, because there is no room to
    /// spread the run into.
    /// </summary>
    [TestCase]
    public void AnAnnotationTooWideForTheLineStartsAtTheHead()
    {
        var elements = new List<DrawElement> { Ruby("東", RubyDistribution.Group) };

        DrawElement[] source = [.. elements];

        // A 32px measure: the annotated character (16px) fits, the annotation (four times that) cannot.
        using var engine = new TypographyEngine(new TypographySettings
        {
            MaxWidth = 32f,
            LanguageTag = "ja",
            FirstLineIndent = 0,
            Alignment = TextAlignment.Left,
        });

        List<LayoutLine> lines = engine.PrepareAndLayout(source, out _);
        RubyAnnotation ruby = default;
        float characterStart = 0f;

        foreach (LayoutElement element in engine.GetLayoutElements(source))
        {
            if (element.Ruby is { } found)
            {
                ruby = found;
                characterStart = element.Position.X;
            }
        }

        AssertThat(lines.Count).IsEqual(1);
        AssertThat(ruby.Width > lines[0].LineRight - lines[0].LineLeft).OverrideFailureMessage(
            $"the annotation is {ruby.Width:F3}px and the line {lines[0].LineRight - lines[0].LineLeft:F3}px, so this "
            + "case does not exercise an annotation the line cannot hold").IsTrue();
        AssertThat(Math.Abs(ruby.X - lines[0].LineLeft) < 0.01f).OverrideFailureMessage(
            $"the annotation starts at {ruby.X:F3}, before the line head at {lines[0].LineLeft:F3}")
            .IsTrue();
        AssertThat(characterStart > lines[0].LineLeft + 0.01f).OverrideFailureMessage(
            $"the annotated character starts at {characterStart:F3}: the line did not give way for the annotation")
            .IsTrue();
    }

    /// <summary>
    /// The content box of a column is measured along the column. An annotation's numbers name the pen and the run
    /// down the column, so reading its X and its width as a horizontal extent gives the block coordinate - which
    /// came out as a content box a whole page long for a column a fifth of it high.
    /// </summary>
    [TestCase]
    public void TheContentBoxOfAColumnIsMeasuredAlongTheColumn()
    {
        var elements = new List<DrawElement>
        {
            Ruby("振り仮名", RubyDistribution.Mono),
            Text("の中文"),
        };

        DrawElement[] source = [.. elements];

        using var engine = new TypographyEngine(new TypographySettings
        {
            MaxWidth = 200f,
            MaxHeight = 300f,
            WritingMode = WritingMode.VerticalRl,
            LanguageTag = "ja",
            FirstLineIndent = 0,
            Alignment = TextAlignment.Left,
        });

        engine.PrepareAndLayout(source, out Vector2 contentSize);
        RubyAnnotation ruby = default;
        float lastElementEnd = 0f;

        foreach (LayoutElement element in engine.GetLayoutElements(source))
        {
            if (element.Ruby is { } found)
                ruby = found;

            lastElementEnd = Math.Max(lastElementEnd, element.Position.Y + element.Size.Y);
        }

        AssertThat(ruby.Width > 0f).OverrideFailureMessage("the fixture produced no annotation").IsTrue();

        // Down a column the annotation's baseline is its pen and its width is the run below it.
        AssertThat(ruby.BaselineY + ruby.Width <= contentSize.Y + 0.01f).OverrideFailureMessage(
            $"the annotation ends at {ruby.BaselineY + ruby.Width:F3} on the inline axis and the content box is "
            + $"{contentSize.Y:F3} deep").IsTrue();

        // A column may overhang its boxes by about a glyph - a mark or an annotation - and not by the block
        // coordinate, which is what a page-sized content box meant.
        AssertThat(contentSize.Y <= lastElementEnd + ruby.FontSize + 0.01f).OverrideFailureMessage(
            $"the content box is {contentSize.Y:F3} deep while the elements reach {lastElementEnd:F3}, with an "
            + $"annotation font of {ruby.FontSize:F3}").IsTrue();
    }

    /// <summary>
    /// The content box covers what is drawn rather than only the elements' own boxes: an annotation can end past
    /// the character it annotates, and a scroll region sized by the elements alone would clip it. This fixture makes
    /// the annotation the widest thing on the page, which is the case the element geometry cannot describe.
    /// </summary>
    [TestCase]
    public void TheContentBoxCoversAnOverhangingAnnotation()
    {
        // A plain character first, so the annotated run is not at the line's start: that is the case the content box
        // is about - an annotation centred over a run reaches past it on both sides. (A group annotation at the
        // line's start is spread over its run instead, so it overhangs nothing: see
        // AGroupAnnotationWiderThanItsRunStaysInsideTheLine.)
        var elements = new List<DrawElement> { Text("の"), Ruby("東", RubyDistribution.Group) };

        DrawElement[] source = [.. elements];

        using var engine = new TypographyEngine(new TypographySettings
        {
            MaxWidth = 200f,
            LanguageTag = "ja",
            FirstLineIndent = 0,
            Alignment = TextAlignment.Left,
        });

        List<LayoutLine> lines = engine.PrepareAndLayout(source, out Vector2 contentSize);
        RubyAnnotation ruby = default;
        float characterEnd = 0f;

        foreach (LayoutElement element in engine.GetLayoutElements(source))
        {
            if (element.Ruby is { } found)
                ruby = found;

            characterEnd = Math.Max(characterEnd, element.Position.X + element.Size.X);
        }

        AssertThat(lines.Count).IsEqual(1);
        AssertThat(ruby.Width > 0f).OverrideFailureMessage("the fixture produced no annotation").IsTrue();
        AssertThat(characterEnd > 0f).OverrideFailureMessage("the fixture laid nothing out").IsTrue();
        AssertThat(ruby.X + ruby.Width > characterEnd).OverrideFailureMessage(
            $"the annotation ends at {ruby.X + ruby.Width:F3} and the characters at {characterEnd:F3}, so this case "
            + "does not exercise an annotation that reaches past them").IsTrue();
        AssertThat(contentSize.X >= ruby.X + ruby.Width - 0.01f).OverrideFailureMessage(
            $"the content box is {contentSize.X:F3}px wide and the annotation ends at {ruby.X + ruby.Width:F3}: "
            + "a scroll region sized by it would clip the annotation").IsTrue();
    }

    /// <summary>
    /// The same rule at the other end: a character whose annotation would reach past the line's end is moved to
    /// the next line instead, because the line reserves the overhang of the run that ends it. Without that reserve
    /// the annotation is drawn outside the line and the content box reports a size the reader cannot see.
    /// </summary>
    [TestCase]
    public void ACharacterWhoseAnnotationWouldOverhangTheLineEndMovesDown()
    {
        // Eleven plain characters (176px) plus the annotated one (16px) fill a 192px measure exactly; the
        // annotation is wider than its character, so the line's end has to give way - or keep the character out.
        var elements = new List<DrawElement>
        {
            Text("一二三四五六七八九十一二"),
            Ruby("東", RubyDistribution.Group),
        };

        DrawElement[] source = [.. elements];

        using var engine = new TypographyEngine(new TypographySettings
        {
            MaxWidth = 192f,
            LanguageTag = "ja",
            FirstLineIndent = 0,
            Alignment = TextAlignment.Left,
        });

        List<LayoutLine> lines = engine.PrepareAndLayout(source, out _);
        int annotatedLine = -1;
        float annotationEnd = 0f;

        foreach (LayoutElement element in engine.GetLayoutElements(source))
        {
            if (element.Ruby is { } ruby)
            {
                annotatedLine = element.LineIndex;
                annotationEnd = ruby.X + ruby.Width;
            }
        }

        AssertThat(annotatedLine).OverrideFailureMessage("the fixture produced no annotation").IsGreater(0);
        AssertThat(annotationEnd <= lines[annotatedLine].LineRight + 0.01f).OverrideFailureMessage(
            $"the annotation ends at {annotationEnd:F3} and line {annotatedLine} ends at "
            + $"{lines[annotatedLine].LineRight:F3}")
            .IsTrue();
    }

    /// <summary>
    /// Japanese puts annotations between the lines (jlreq's 行間処理): the line does not grow, so the author's
    /// line spacing is what has to make room.
    /// </summary>
    [TestCase]
    public void AnAnnotatedLineGrowsOnBothSidesOfTheLineGap()
    {
        // jlreq lets ruby fall into the line gap the author's spacing provides, and clreq expects a line gap wide
        // enough to hold it; neither makes the layout work out when the author gave no spacing at all, which is the
        // state this engine ships its own examples in. The engine therefore reserves the band itself, for every
        // placement: an annotated line is taller than the same line without an annotation, in Japanese as much as in
        // Chinese, and two annotated lines cannot overlap.
        LayoutResult japanese = LayOut(Ruby("東京", RubyDistribution.Group), "ja");
        LayoutResult chinese = LayOut(Ruby("東京", RubyDistribution.Group), "zh-Hans");
        LayoutResult plain = LayOut(null, "ja");

        AssertThat(japanese.LineHeight > plain.LineHeight + 1f).OverrideFailureMessage(
            $"the Japanese line is {japanese.LineHeight:F3}px tall with an annotation and {plain.LineHeight:F3}px "
            + "without one, so nothing was reserved for the band").IsTrue();

        AssertThat(Math.Abs(japanese.LineHeight - chinese.LineHeight) < 1f).OverrideFailureMessage(
            $"the two conventions grew the line differently: {japanese.LineHeight:F3} / {chinese.LineHeight:F3}")
            .IsTrue();
    }

    /// <summary>
    /// The annotation does not change the base text: its width, its source range and the characters it reports
    /// stay the ones the caller wrote.
    /// </summary>
    [TestCase]
    public void TheBaseTextIsUnchangedByItsAnnotation()
    {
        // Both layouts have the same shape: the annotated run replaces the plain one, so an element-by-element
        // comparison is meaningful.
        LayoutResult plain = LayOutPlainBase();
        LayoutResult annotated = LayOut(Ruby("東京", RubyDistribution.Group), "zh-Hans");

        AssertThat(annotated.Elements.Count).IsEqual(plain.Elements.Count);

        for (int i = 0; i < plain.Elements.Count; i++)
        {
            AssertThat(annotated.Elements[i].Size.X).IsEqual(plain.Elements[i].Size.X);
            AssertThat(annotated.Elements[i].Text ?? string.Empty)
                .IsEqual(plain.Elements[i].Text ?? string.Empty);
            AssertThat(annotated.Elements[i].SourceRange.ToString())
                .IsEqual(plain.Elements[i].SourceRange.ToString());
        }
    }

    /// <summary>
    /// An annotated run is one unit: no break is allowed between the clusters that share an annotation, so the
    /// annotation can never end up on a different line than its base text.
    /// </summary>
    [TestCase]
    public void AnAnnotatedRunIsKeptTogether()
    {
        DrawElement[] elements =
        [
            Text("前面这些字把行占满，"),
            Ruby("東京", RubyDistribution.Group),
            Text("后面继续。"),
        ];

        using var engine = new TypographyEngine(new TypographySettings
        {
            MaxWidth = 120f,
            LanguageTag = "zh-Hans",
            FirstLineIndent = 0,
            Alignment = TextAlignment.Left,
        });

        engine.PrepareAndLayout(elements, out _);
        IReadOnlyList<Boundary> boundaries = engine.LastBoundaries;
        int rubyStart = FindFirstClusterOf(engine, elements, 1);

        AssertThat(rubyStart).OverrideFailureMessage("the annotated element produced no cluster").IsGreater(0);

        // The position inside the run is the one that must be forbidden, and the dump has to say why.
        AssertThat(boundaries[rubyStart].ForbiddenToBreak).OverrideFailureMessage(
            $"a break was allowed inside an annotated run: {boundaries[rubyStart].Reason}").IsTrue();

        // And no line may split the run: both of its clusters report the same line.
        int lineOfFirst = -1;

        foreach (LayoutElement element in engine.GetLayoutElements(elements))
        {
            if (element.SourceIndex != 1 || element.GlyphRun is null)
                continue;

            if (lineOfFirst < 0)
                lineOfFirst = element.LineIndex;
            else
                AssertThat(element.LineIndex).OverrideFailureMessage(
                    "the annotated run was split across two lines").IsEqual(lineOfFirst);
        }
    }

    /// <summary>
    /// Jukugo ruby is a per-character run whose characters are one unit (jlreq §3.3.7): every character carries
    /// its own annotation — the dump shows them — and no break is allowed anywhere inside the run, which is what
    /// separates it from mono.
    /// </summary>
    [TestCase]
    public void JukugoRubyAnnotatesEveryCharacterAndKeepsTheRunTogether()
    {
        DrawElement[] elements =
        [
            Text("前面这些字把行占满"),
            Ruby("東京", RubyDistribution.Jukugo),
            Text("后面继续。"),
        ];

        var settings = new TypographySettings
        {
            MaxWidth = 120f,
            LanguageTag = "ja",
            FirstLineIndent = 0,
            Alignment = TextAlignment.Left,
        };

        using var engine = new TypographyEngine(settings);
        engine.PrepareAndLayout(elements, out _);

        int annotated = 0;
        int lineOfFirst = -1;

        foreach (LayoutElement element in engine.GetLayoutElements(elements))
        {
            if (element.Ruby is not { } ruby)
                continue;

            annotated++;
            AssertThat(ruby.Reason).IsEqual("Ruby:Jukugo");
            AssertThat(ruby.Text.Length > 0).OverrideFailureMessage("a piece has no annotation text").IsTrue();

            if (lineOfFirst < 0)
                lineOfFirst = element.LineIndex;
            else
                AssertThat(element.LineIndex).IsEqual(lineOfFirst);
        }

        AssertThat(annotated).OverrideFailureMessage("every base character of the run carries an annotation")
            .IsEqual(2);

        // The room the reading needed shows up in the base run's own width: the character whose reading is three ruby
        // characters long is given the room that reading asks for beyond it (jlreq §F.3's inter-character spacing).
        float runWidth = 0f;

        foreach (LayoutElement element in engine.GetLayoutElements(elements))
        {
            if (element.SourceIndex == 1 && element.GlyphRun is not null)
                runWidth += element.Size.X;
        }

        AssertThat(runWidth > 32f).OverrideFailureMessage(
            $"the annotated run stayed {runWidth:F3}px wide, so no base space was added").IsTrue();
    }

    /// <summary>
    /// A character whose reading is longer than two ruby characters is given the room jlreq §F.3 asks for, half
    /// before itself and half after it; a character whose own reading fits (one or two ruby characters at the half
    /// size) is given nothing, because its reading is already inside it.
    /// <para>
    /// Three ruby characters on a 16px character ask for one ruby character of room - 8px at the half size - and
    /// §F.4 states the result as a quarter em of the base size on either side, which is the 4px asserted here.
    /// </para>
    /// </summary>
    [TestCase]
    public void ALongReadingIsGivenHalfItsRoomBeforeAndAfterItsCharacter()
    {
        // 険 carries "けん" and 峻 "しゅん": the second reading is three ruby characters, the first two.
        DrawElement[] elements = [Text("山"), Jukugo("険峻", "けんしゅん"), Text("谷")];
        List<LayoutElement> laidOut = LayOutJapanese(elements);

        float before = GapBetween(laidOut[1], laidOut[2]);
        float after = GapBetween(laidOut[2], laidOut[3]);
        float aroundTheShortReading = GapBetween(laidOut[0], laidOut[1]);

        AssertThat(Math.Abs(before - 4f) < 0.01f).OverrideFailureMessage(
            $"峻 is given {before:F3}px before it, where jlreq §F.4 asks for a quarter em of the base size (4px)")
            .IsTrue();

        AssertThat(Math.Abs(after - 4f) < 0.01f).OverrideFailureMessage(
            $"峻 is given {after:F3}px after it, where jlreq §F.4 asks for a quarter em of the base size (4px)")
            .IsTrue();

        AssertThat(Math.Abs(aroundTheShortReading) < 0.01f).OverrideFailureMessage(
            $"険 carries two ruby characters, which fit inside its own character, yet {aroundTheShortReading:F3}px of "
            + "room was added before it").IsTrue();
    }

    /// <summary>
    /// What a reading cannot fit inside its own character reaches over the characters beside it first, which is
    /// jlreq §F.2's order: the other characters of the same compound word first, then the kana and punctuation
    /// around it - §3.3.8 allows that up to one em of the ruby size and forbids it over the ideographic characters.
    /// Only what is left after that widens the base text, so a reading the neighbours can take asks for no
    /// inter-character spacing at all.
    /// </summary>
    [TestCase]
    public void AReadingReachesOverKanaAndPunctuationButNotOverIdeographs()
    {
        List<LayoutElement> betweenIdeographs =
            LayOutJapanese([Text("山"), Jukugo("険峻", "けんしゅん"), Text("谷")]);
        List<LayoutElement> beforeKana =
            LayOutJapanese([Text("山"), Jukugo("険峻", "けんしゅん"), Text("な道")]);
        List<LayoutElement> beforePunctuation =
            LayOutJapanese([Text("山"), Jukugo("険峻", "けんしゅん"), Text("、そして")]);

        float besideIdeographs = GapBetween(betweenIdeographs[1], betweenIdeographs[2]);

        AssertThat(besideIdeographs > 3.9f).OverrideFailureMessage(
            $"the reading reaches over the ideographic characters around it and asks for {besideIdeographs:F3}px "
            + "instead of widening the base text").IsTrue();

        float besideKana = GapBetween(beforeKana[1], beforeKana[2]);

        AssertThat(Math.Abs(besideKana) < 0.01f).OverrideFailureMessage(
            $"the reading could reach over the hiragana after it (§3.3.8) yet {besideKana:F3}px of base text was "
            + "widened anyway").IsTrue();

        float besidePunctuation = GapBetween(beforePunctuation[1], beforePunctuation[2]);

        AssertThat(Math.Abs(besidePunctuation) < 0.01f).OverrideFailureMessage(
            $"the reading could reach over the punctuation after it (§3.3.8) yet {besidePunctuation:F3}px of base "
            + "text was widened anyway").IsTrue();
    }

    /// <summary>
    /// Whitespace in a reading separates the parts the caller wants on each character, and is not part of the reading
    /// itself: it is not shaped, not drawn and not counted, so <c>"とう きょう"</c> over 東京 lays out exactly as
    /// <c>"とうきょう"</c> does.
    /// </summary>
    [TestCase]
    public void WhitespaceInAReadingSeparatesItAndIsNotSet()
    {
        string spaced = PiecesOf("東京", "とう きょう", RubyDistribution.Mono);
        string plain = PiecesOf("東京", "とうきょう", RubyDistribution.Mono);

        AssertThat(spaced).OverrideFailureMessage(
            $"the reading with separators was cut into '{spaced}'").IsEqual("とう|きょう");

        AssertThat(spaced).OverrideFailureMessage(
            "a separator reached the annotation, so the reading is neither cut nor positioned as the plain one is")
            .IsEqual(plain);
    }

    /// <summary>
    /// When the caller writes one group per character, the reading is cut where the caller cut it - which is the only
    /// cut that keeps a reading of groups with different lengths on the characters they belong to (<c>hàn</c> over 汉,
    /// <c>yǔ</c> over 语; cutting by count would split both groups).
    /// </summary>
    [TestCase]
    public void AReadingIsCutWhereTheCallerCutIt()
    {
        AssertThat(PiecesOf("漢語", "hàn yǔ", RubyDistribution.Mono)).IsEqual("hàn|yǔ");
        AssertThat(PiecesOf("日本語", "に ほん ご", RubyDistribution.Mono)).IsEqual("に|ほん|ご");
        AssertThat(PiecesOf("振り仮名", "ふ り が な", RubyDistribution.Mono)).IsEqual("ふ|り|が|な");
    }

    /// <summary>
    /// A reading whose groups do not put one on each character says nothing about which group belongs where, so it is
    /// cut by length instead - and the separators are still not drawn.
    /// </summary>
    [TestCase]
    public void AReadingWithOtherThanOneGroupPerCharacterIsCutByLength()
    {
        AssertThat(PiecesOf("東京", "とう きょう です", RubyDistribution.Mono)).IsEqual("とうき|ょうです");
    }

    /// <summary>
    /// The room one gap may take is this engine's own value - half an em of the base size, which is one ruby
    /// character at the half size annotations are measured with, and is the most any of jlreq's own worked examples
    /// asks of a single gap. A reading long enough to ask for more stops there, and its annotation may still meet
    /// the one beside it: at that point the method has given the base text all the room it is allowed to.
    /// </summary>
    [TestCase]
    public void AGapStopsAtTheEnginesCapOfOneRubyCharacter()
    {
        // 志 carries a five-character reading: 40px at the half size against a 16px character, so the reading asks
        // for 24px of room and would put 12px on either side of it.
        List<LayoutElement> laidOut = LayOutJapanese([Text("山"), Jukugo("志", "こころざし"), Text("谷")]);

        float before = GapBetween(laidOut[0], laidOut[1]);
        float after = GapBetween(laidOut[1], laidOut[2]);

        AssertThat(Math.Abs(before - 8f) < 0.01f).OverrideFailureMessage(
            $"the gap before the character is {before:F3}px where the engine's cap is one ruby character (8px)")
            .IsTrue();

        AssertThat(Math.Abs(after - 8f) < 0.01f).OverrideFailureMessage(
            $"the gap after the character is {after:F3}px where the engine's cap is one ruby character (8px)")
            .IsTrue();
    }

    /// <summary>
    /// The room §F.3 gives a run ends up between its readings, which is what the distribution is for: each reading
    /// stays centred on its own character and the room that character was given belongs to the gap beside it, not to
    /// the box the reading is centred on. Two readings wider than their characters are the case that needs it most -
    /// and mono ruby, which centres each reading without making room, is what happens without it.
    /// </summary>
    [TestCase]
    public void TheReadingsOfAJukugoRunDoNotReachIntoEachOther()
    {
        // 承 carries three ruby characters and 諾 two, and the run opens the paragraph: a reading is pushed onto its
        // neighbour most easily where nothing precedes it.
        List<LayoutElement> jukugo = LayOutJapanese([Annotated("承諾", "しょう だく", RubyDistribution.Jukugo), Text("する")]);
        List<LayoutElement> mono = LayOutJapanese([Annotated("承諾", "しょう だく", RubyDistribution.Mono), Text("する")]);

        float overlap = ReadingOverlap(jukugo);

        AssertThat(overlap < 0.01f).OverrideFailureMessage(
            $"the readings of the jukugo run reach {overlap:F3}px into each other, so the room that run was given did "
            + "not end up between the readings").IsTrue();

        AssertThat(ReadingOverlap(mono) > 0.5f).OverrideFailureMessage(
            "mono ruby centres each reading on its own character and makes no room for it, so two readings this wide "
            + "are expected to meet here: without that, this case would no longer show what jukugo is for").IsTrue();
    }

    /// <summary>
    /// A Bopomofo tone mark is not a symbol of the reading: it sits against the corner of the last symbol and is
    /// given no cell of its own (clreq §5.5.3.3), so it reaches past the column the annotation is set in. The room
    /// the annotated character gives that column therefore has to cover the mark as well as the convention's half a
    /// character - a room measured with the convention's number alone left the mark sitting on the next character.
    /// </summary>
    [TestCase]
    public void ABopomofoToneMarkStaysInsideTheRoomItsCharacterGaveIt()
    {
        // ㄏㄠˇ carries the third-tone mark, which reaches out of the column towards the next character.
        DrawElement annotated = Annotated("號", "ㄏㄠˇ", RubyDistribution.Mono);

        List<LayoutElement> laidOut = LayOutIn("zh-Hant", annotated);

        AssertThat(laidOut.Count).OverrideFailureMessage("the fixture produced one element only").IsGreater(1);

        LayoutElement first = laidOut[0];
        LayoutElement next = laidOut[1];
        RubyAnnotation ruby = first.Ruby!.Value;
        float inkRight = float.MinValue;

        for (int glyph = 0; glyph < ruby.Glyphs!.Length; glyph++)
            inkRight = Mathf.Max(inkRight, ColumnInkOf(ruby, glyph).Right);

        AssertThat(inkRight > first.Position.X + (first.Size.X - ruby.BandWidth)).OverrideFailureMessage(
            $"the annotation's ink reaches {inkRight:F3}px, inside the {ruby.BandWidth:F3}px room it was given at "
            + $"the end of a {first.Size.X:F3}px character: this case no longer exercises a mark that reaches out")
            .IsTrue();

        AssertThat(inkRight <= next.Position.X + 0.01f).OverrideFailureMessage(
            $"the annotation's ink reaches {inkRight:F3}px while the next character starts at {next.Position.X:F3}, "
            + "so the tone mark is drawn on it").IsTrue();
    }

    /// <summary>Lay out one horizontal element of a language, followed by a plain character.</summary>
    /// <param name="languageTag">Language the paragraph declares.</param>
    /// <param name="element">The element to lay out.</param>
    /// <returns>The laid-out elements, in reading order.</returns>
    private static List<LayoutElement> LayOutIn(string languageTag, DrawElement element)
    {
        DrawElement sized = element with { FontSize = 26 };

        DrawElement[] elements = [sized, Text("後")];

        using var engine = new TypographyEngine(new TypographySettings
        {
            MaxWidth = 400f,
            LanguageTag = languageTag,
            FirstLineIndent = 0,
            Alignment = TextAlignment.Left,
        });

        engine.PrepareAndLayout(elements, out _);
        return engine.GetLayoutElements(elements);
    }

    /// <summary>
    /// An emphasis mark is centred on its character and sits on the side its language puts it on: below for
    /// Chinese, above for Japanese.
    /// </summary>
    [TestCase]
    public void EmphasisMarksSitWhereTheirLanguagePutsThem()
    {
        LayoutResult chinese = LayOutEmphasis("这段文字", "zh-Hans");
        LayoutResult japanese = LayOutEmphasis("この文", "ja");

        AssertThat(chinese.Marquee!.Value.Side).IsEqual(EmphasisSide.Below);
        AssertThat(japanese.Marquee!.Value.Side).IsEqual(EmphasisSide.Above);
        AssertThat(chinese.Marquee!.Value.Mark).IsEqual("\u25CF");
        AssertThat(japanese.Marquee!.Value.Mark).IsEqual("\u2022");

        LayoutElement element = chinese.Elements[0];
        EmphasisMarkGeometry mark = element.Emphasis!.Value;

        AssertThat(Math.Abs(mark.X - (element.Position.X + (element.Size.X * 0.5f))) < 0.01f).OverrideFailureMessage(
            $"the mark is at {mark.X:F3} but the character centre is {element.Position.X + (element.Size.X * 0.5f):F3}")
            .IsTrue();
    }

    /// <summary>
    /// Traditional Chinese asks for the Bopomofo position: the annotation band beside the base character and the
    /// annotation itself set down a column of its own (clreq §5.5.3.1 recommends the right-hand position for
    /// Traditional Chinese in either writing mode, and §5.5.3.2 describes the column it sets there).
    /// <para>
    /// The same case pins what the other languages keep. A default that moved for them would be a silent change of
    /// everything they already set, which is why this is a language's own parameter rather than a new engine
    /// default.
    /// </para>
    /// </summary>
    [TestCase]
    public void TraditionalChineseAsksForBopomofoAndNoOtherLanguageDoes()
    {
        AssertThat(PlacementOf("zh-Hant")).IsEqual(RubyPlacement.ReserveBeside);
        AssertThat(OrientationOf("zh-Hant")).IsEqual(RubyOrientation.Vertical);

        // Japanese is checked on its own: jlreq lets an annotation overflow into the line gap instead of reserving a
        // band above the line, which is neither of the two placements the loop below asserts.
        AssertThat(PlacementOf("ja")).OverrideFailureMessage("ja no longer overflows into the line gap")
            .IsEqual(RubyPlacement.OverflowBetweenLines);
        AssertThat(OrientationOf("ja")).OverrideFailureMessage("ja no longer sets its annotations along the line")
            .IsEqual(RubyOrientation.Horizontal);

        foreach (string? tag in new[] { "zh-Hans", "zh", "ko", "en", null })
        {
            string name = tag ?? "no language at all";

            AssertThat(PlacementOf(tag)).OverrideFailureMessage($"{name} no longer reserves above the line")
                .IsEqual(RubyPlacement.ReserveAbove);
            AssertThat(OrientationOf(tag)).OverrideFailureMessage($"{name} no longer sets its annotations along the line")
                .IsEqual(RubyOrientation.Horizontal);
        }
    }

    /// <summary>
    /// The room a Bopomofo annotation needs comes out of the base character's advance and not out of the line:
    /// half an em of base size is added to the annotated character (clreq §5.5.3.2), the annotation starts at the
    /// edge that character ended at before the room was added, and the line is exactly as tall as the same text
    /// without any annotation. The last of the three is the point of the placement: clreq expects the line gap to
    /// be the same whether or not annotations are present.
    /// </summary>
    [TestCase]
    public void BopomofoRoomComesFromTheBaseAdvanceAndNotFromTheLine()
    {
        (List<LayoutElement> annotated, float annotatedHeight) = LayOutOne("zh-Hant", "今", "ㄐㄧㄣ");
        (List<LayoutElement> plain, float plainHeight) = LayOutOne("zh-Hant", "今", null);

        AssertThat(annotatedHeight).OverrideFailureMessage(
            $"the annotated line is {annotatedHeight:F3}px tall and the same line without an annotation "
            + $"{plainHeight:F3}px").IsEqual(plainHeight);

        LayoutElement baseCharacter = annotated[0];
        LayoutElement withoutAnnotation = plain[0];
        float grown = baseCharacter.Size.X - withoutAnnotation.Size.X;

        AssertThat(grown).OverrideFailureMessage(
            $"the annotated character grew by {grown:F3}px instead of half an em").IsEqual(BaseSize * 0.5f);

        RubyAnnotation ruby = baseCharacter.Ruby!.Value;

        AssertThat(ruby.Orientation).OverrideFailureMessage(
            "the annotation of a Traditional Chinese paragraph is no longer set as a column")
            .IsEqual(RubyOrientation.Vertical);

        // The annotation is placed inside the room the character gained, centred on it: the advance the character
        // had before the room was added ends where the room begins, so the column's centre line is half the room
        // past that edge (CSS Ruby's initial `ruby-align: space-around`). Anchoring the column at the edge instead
        // put its ink over the base character and left the rest of the room empty - which is what a reader saw as
        // "the Bopomofo is too small and hugs the left". What is centred is the *ink*: a tone mark reaches out to
        // one side of the pen, so a column placed by its pen would leave that reach hanging over the next character.
        float edge = withoutAnnotation.Position.X + withoutAnnotation.Size.X;
        float inkLeft = float.MaxValue;
        float inkRight = float.MinValue;

        for (int glyph = 0; glyph < ruby.Glyphs!.Length; glyph++)
        {
            (float left, _, float right, _) = ColumnInkOf(ruby, glyph);
            inkLeft = Mathf.Min(inkLeft, left);
            inkRight = Mathf.Max(inkRight, right);
        }

        AssertThat(Math.Abs(ruby.BandWidth - (BaseSize * 0.5f)) < 0.01f).OverrideFailureMessage(
            $"the room the annotation was given is {ruby.BandWidth:F3}px instead of half an em").IsTrue();

        AssertThat(Math.Abs(((inkLeft + inkRight) * 0.5f) - (edge + (ruby.BandWidth * 0.5f))) < 0.5f)
            .OverrideFailureMessage(
                $"the annotation's ink is centred on {(inkLeft + inkRight) * 0.5f:F3} while the room it was given "
                + $"spans [{edge:F3},{edge + ruby.BandWidth:F3}]").IsTrue();

        AssertThat(inkLeft >= edge - 0.5f && inkRight <= edge + ruby.BandWidth + 0.5f).OverrideFailureMessage(
            $"the annotation's ink spans [{inkLeft:F3},{inkRight:F3}] and the room it was given is "
            + $"[{edge:F3},{edge + ruby.BandWidth:F3}], so it is drawn outside it").IsTrue();

        // Its width is the extent along its own reading direction, which for a column is its height: the sum of
        // the annotation glyphs' advances, read downwards.
        float advances = 0f;

        foreach (Glyph glyph in ruby.Glyphs!)
            advances += glyph.Advance;

        AssertThat(Math.Abs(advances - ruby.Width) < 0.01f).OverrideFailureMessage(
            $"the annotation glyphs advance {advances:F3}px while its width is {ruby.Width:F3}px").IsTrue();

        AssertThat(ruby.Width > 0f).IsTrue();
    }

    /// <summary>
    /// A Bopomofo run keeps its own size ratio: clreq §5.5.3.2 states 3:10, and the caller who writes Bopomofo is
    /// who asks for it, because the engine's default is the half size jlreq measures Japanese annotations with.
    /// </summary>
    [TestCase]
    public void TheAnnotationSizeIsTheRatioTheCallerAskedFor()
    {
        (List<LayoutElement> elements, _) = LayOutOne("zh-Hant", "今", "ㄐㄧㄣ");

        AssertThat(elements[0].Ruby!.Value.FontSize).IsEqual(BaseSize * 0.3f);
    }

    /// <summary>
    /// A tone mark is not another symbol of the reading: clreq §5.5.3.3 puts it against the corner of the last
    /// phonetic symbol, and §5.5.3.2 keeps the room reserved beside the base character the same whether or not one is
    /// written. So a reading with a tone mark is exactly as long as the same reading without one - which is what the
    /// engine got wrong by shaping the mark as a symbol with a cell of its own, leaving <c>ㄓㄨˋ</c> one cell longer
    /// than <c>ㄓㄨ</c> and, in the worst case, a reading taller than the character it annotates.
    /// </summary>
    [TestCase]
    public void AToneMarkIsNotASymbolOfTheReading()
    {
        foreach (WritingMode mode in RubyWritingModes)
        {
            (List<LayoutElement> marked, _) = LayOutOne("zh-Hant", "號", "ㄏㄠˋ", mode);
            (List<LayoutElement> plain, _) = LayOutOne("zh-Hant", "號", "ㄏㄠ", mode);

            RubyAnnotation withMark = marked[0].Ruby!.Value;
            RubyAnnotation without = plain[0].Ruby!.Value;

            AssertThat(withMark.Width).OverrideFailureMessage(
                $"{mode}: the reading with a tone mark is {withMark.Width:F3}px long and the same reading without "
                + $"one {without.Width:F3}px").IsEqual(without.Width);

            // Two symbols at the 3:10 ratio the fixture asks for: the mark added nothing to that. The tolerance is
            // HarfBuzz's own: advances come back quantised to 1/64 of a pixel, so two cells read as 2 x 4.797 and
            // not as 9.6 exactly.
            AssertThat(Math.Abs(without.Width - (without.FontSize * 2f)) < 0.05f).OverrideFailureMessage(
                $"{mode}: two symbols of {without.FontSize:F3}px are {without.Width:F3}px together").IsTrue();

            Glyph mark = withMark.Glyphs![^1];

            AssertThat(mark.Advance).OverrideFailureMessage(
                $"{mode}: the tone mark still advances the pen by {mark.Advance:F3}px").IsEqual(0f);

            // The room the base character gave the annotation does not depend on the tone, which is the other half of
            // clreq §5.5.3.2's rule and the reason "reading with" and "reading without" cannot be told apart here.
            AssertThat(withMark.BandWidth).IsEqual(without.BandWidth);
        }
    }

    /// <summary>
    /// A non-neutral tone mark hangs outside the last symbol's cell and straddles the top edge of that cell: "outside
    /// the upper right corner of the last phonetic symbol", with "half the space taken by a tone mark above the top of
    /// the adjacent phonetic character" (clreq §5.5.3.3). Outside means clear of the column, not on top of it - the
    /// mark is what tells the tone apart, so it may not sit on the symbol it follows.
    /// </summary>
    [TestCase]
    public void ANonNeutralToneMarkHangsAtTheLastSymbolsUpperRightCorner()
    {
        foreach (WritingMode mode in RubyWritingModes)
        {
            (List<LayoutElement> elements, _) = LayOutOne("zh-Hant", "號", "ㄏㄠˋ", mode);
            RubyAnnotation ruby = elements[0].Ruby!.Value;

            (float left, float top, float right, float bottom) = ColumnInkOf(ruby, ruby.Glyphs!.Length - 1);

            float columnEdge = ruby.X + (ruby.FontSize * 0.5f);
            float lastCellTop = ruby.BaselineY + ruby.Width - ruby.Glyphs[^2].Advance;

            AssertThat(left >= columnEdge - 0.01f).OverrideFailureMessage(
                $"{mode}: the mark's ink starts at {left:F3} while the column's own cell ends at {columnEdge:F3}, so "
                + "the mark is drawn over the symbols it belongs to").IsTrue();

            AssertThat(right > columnEdge).OverrideFailureMessage(
                $"{mode}: the mark's ink spans [{left:F3},{right:F3}], which lies inside the column").IsTrue();

            AssertThat(top < lastCellTop && bottom > lastCellTop).OverrideFailureMessage(
                $"{mode}: the mark's ink spans y=[{top:F3},{bottom:F3}] around the corner at {lastCellTop:F3}, so it "
                + "does not straddle the top edge of the last symbol's cell").IsTrue();

            AssertThat(Math.Abs(((top + bottom) * 0.5f) - lastCellTop) < 0.5f).OverrideFailureMessage(
                $"{mode}: the mark's ink is centred on {((top + bottom) * 0.5f):F3} and the corner is at "
                + $"{lastCellTop:F3}").IsTrue();
        }
    }

    /// <summary>
    /// A checked tone mark sits at the lower right of the column: "the dialectal checked tones are set outside the
    /// lower right corner of the phonetic symbols" (clreq §5.5.3.3), so its ink ends where the reading ends instead
    /// of hanging below it.
    /// </summary>
    [TestCase]
    public void ACheckedToneMarkSitsAtTheFootOfTheReading()
    {
        foreach (WritingMode mode in RubyWritingModes)
        {
            (List<LayoutElement> elements, _) = LayOutOne("zh-Hant", "號", "ㄏㄠㆷ", mode);
            RubyAnnotation ruby = elements[0].Ruby!.Value;

            (float left, _, float right, float bottom) = ColumnInkOf(ruby, ruby.Glyphs!.Length - 1);

            float columnEdge = ruby.X + (ruby.FontSize * 0.5f);
            float columnEnd = ruby.BaselineY + ruby.Width;

            AssertThat(left >= columnEdge - 0.01f).OverrideFailureMessage(
                $"{mode}: the mark's ink starts at {left:F3} while the column's own cell ends at {columnEdge:F3}")
                .IsTrue();

            AssertThat(right > columnEdge).OverrideFailureMessage(
                $"{mode}: the mark's ink spans [{left:F3},{right:F3}], which lies inside the column").IsTrue();

            AssertThat(Math.Abs(bottom - columnEnd) < 0.5f).OverrideFailureMessage(
                $"{mode}: the mark's ink ends at y={bottom:F3} while the reading ends at {columnEnd:F3}, so the mark "
                + "is not at the column's foot").IsTrue();
        }
    }

    /// <summary>
    /// The neutral tone comes before the reading and takes a cell of its own - a thin one: "in vertical Bopomofo the
    /// width of the space taken by the neutral tone mark does not change but the height ratio to the base character
    /// should be 1:15" (clreq §5.5.3.2), which is what keeps <c>˙ㄗ</c> from spending a whole symbol's room on a dot.
    /// </summary>
    [TestCase]
    public void TheNeutralToneComesBeforeTheReadingInAThinCell()
    {
        foreach (WritingMode mode in RubyWritingModes)
        {
            (List<LayoutElement> elements, _) = LayOutOne("zh-Hant", "桌", "˙ㄗ", mode);
            RubyAnnotation ruby = elements[0].Ruby!.Value;

            Glyph dot = ruby.Glyphs![0];
            Glyph symbol = ruby.Glyphs[1];
            float thin = BaseSize / 15f;

            AssertThat(dot.Advance).OverrideFailureMessage(
                $"{mode}: the neutral tone mark takes {dot.Advance:F3}px of the reading instead of {thin:F3}px")
                .IsEqual(thin);
            AssertThat(dot.Advance < symbol.Advance).OverrideFailureMessage(
                $"{mode}: the neutral tone mark takes as much room as a symbol ({dot.Advance:F3}px)").IsTrue();

            AssertThat(Math.Abs(ruby.Width - (thin + symbol.Advance)) < 0.01f).OverrideFailureMessage(
                $"{mode}: the reading is {ruby.Width:F3}px long, so the thin cell is not at its head").IsTrue();

            // Centred in the thin cell, on the column's own line: the dot is what a reader looks for before the
            // symbols, and hanging it on a corner would put it inside the first symbol's cell instead.
            (float left, float top, float right, float bottom) = ColumnInkOf(ruby, 0);
            float cellMiddle = ruby.BaselineY + (thin * 0.5f);

            AssertThat(Math.Abs(((top + bottom) * 0.5f) - cellMiddle) < 0.5f).OverrideFailureMessage(
                $"{mode}: the dot is centred on {((top + bottom) * 0.5f):F3} while its cell centres on {cellMiddle:F3}")
                .IsTrue();

            AssertThat(Math.Abs(((left + right) * 0.5f) - ruby.X) < 0.5f).OverrideFailureMessage(
                $"{mode}: the dot is centred on {((left + right) * 0.5f):F3} while the column's line is at {ruby.X:F3}")
                .IsTrue();
        }
    }

    /// <summary>
    /// An annotation reports the room its band has to hold, and that room is the ink its glyphs leave - the larger of
    /// it and the annotation font's own ascent plus descent (clreq §5.5.3.2 has the band hold the tone marks, which
    /// rise above the ascent, and
    /// [`Doc/Typography/annotations.md`](../../Doc/Typography/annotations.md) states the same rule).
    /// <para>
    /// The value is checked against ink measured here from the glyphs the layout published, through the conventions
    /// the renderer draws them with. That is what makes the case catch the two ways this report has been wrong: a
    /// report of zero (nothing was measured at all, because the annotation's glyphs come from a fallback face rather
    /// than from the element's own font), and an extent measured along the wrong axis - a column's symbols share one
    /// line across it, so a column's ink does not grow with the number of symbols, while a pen walked across it does.
    /// </para>
    /// </summary>
    [TestCase]
    public void AnAnnotationReportsTheRoomItsBandHasToHold()
    {
        foreach (WritingMode mode in RubyWritingModes)
        {
            // Traditional Chinese: the annotation is a column, one symbol under the next, and it carries a tone mark
            // that hangs outside that column.
            (PreparedContent column, _) = LayoutWithMeasure("zh-Hant", "號", "ㄏㄠˋ", mode);
            AssertInkExtentMatchesTheGlyphs(column.Rubies[0], vertical: true, $"{mode} Bopomofo column");

            // Two pieces, one of them tone-marked: the report is the room of the piece that needs the most.
            (PreparedContent mono, _) = LayoutWithMeasure("zh-Hant", "調號", "ㄉㄧㄠˋ ㄏㄠˋ", mode);
            AssertInkExtentMatchesTheGlyphs(mono.Rubies[0], vertical: true, $"{mode} per-character Bopomofo");
        }

        // Japanese sets its annotation along the line, where the ink is measured from the baseline instead of from
        // the column's own line.
        (PreparedContent line, _) = LayoutWithMeasure("ja", "東", "とうきょう");
        AssertInkExtentMatchesTheGlyphs(line.Rubies[0], vertical: false, "Japanese annotation along the line");
    }

    /// <summary>
    /// A Bopomofo annotation is set along the line when the document declares no language that sets it as a column -
    /// the default profile reserves the band above the line and lays the annotation out along it (clreq §5.5.3.1's
    /// other standard form, Bopomofo above the character). The tone marks follow the convention there too: no cell of
    /// their own, ink at the last symbol's upper right with half of the mark's space past it, and a neutral tone in
    /// front of the reading in a thin cell.
    /// </summary>
    [TestCase]
    public void BopomofoToneMarksFollowTheLineWhenTheAnnotationIsSetAlongIt()
    {
        (PreparedContent prepared, List<LayoutElement> elements) = LayoutWithMeasure(null, "號", "ㄏㄠˋ");
        MeasuredRuby ruby = prepared.Rubies[0];
        RubyAnnotation annotation = elements[0].Ruby!.Value;

        AssertThat(annotation.Orientation).OverrideFailureMessage(
            "an undeclared language no longer sets its annotation along the line, so this case checks nothing")
            .IsEqual(RubyOrientation.Horizontal);

        Glyph mark = annotation.Glyphs![^1];

        AssertThat(mark.Advance).OverrideFailureMessage(
            $"the mark still advances the pen by {mark.Advance:F3}px along the line").IsEqual(0f);

        AssertThat(Math.Abs(annotation.Width - (annotation.FontSize * 2f)) < 0.05f).OverrideFailureMessage(
            $"the reading is {annotation.Width:F3}px long, so the mark took a cell of its own").IsTrue();

        // The mark sits at the last symbol's upper right: its ink reaches past the pen that symbol ended on, while
        // half of the mark's space belongs over that end rather than beyond it (clreq §5.5.3.3's horizontal Bopomofo),
        // and it reaches no higher than the annotation's own box - beside the symbol, not over it.
        (float left, float top, float right, _) = LineInkOf(annotation, annotation.Glyphs.Length - 1);
        float pen = annotation.X;

        for (int i = 0; i < annotation.Glyphs.Length - 1; i++)
            pen += annotation.Glyphs[i].Advance;

        AssertThat(right > pen).OverrideFailureMessage(
            $"the mark's ink spans [{left:F3},{right:F3}] while the symbol ends at {pen:F3}, so the mark is not "
            + "beyond the last symbol").IsTrue();

        AssertThat(left < pen).OverrideFailureMessage(
            $"the mark's ink starts at {left:F3}, at or past the symbol's own end at {pen:F3}: half of its space "
            + "belongs over that end").IsTrue();

        AssertThat(top >= annotation.BaselineY - ruby.Ascent - 0.5f).OverrideFailureMessage(
            $"the mark's ink starts at y={top:F3}, above the annotation's own box whose top is "
            + $"{annotation.BaselineY - ruby.Ascent:F3}").IsTrue();

        // A neutral tone is still a thin cell, still in front of the reading, and it does not cost the reading a
        // symbol's room: only 1:15 of the base size is added to what the symbols take (clreq §5.5.3.2's note).
        (_, List<LayoutElement> neutralElements) = LayoutWithMeasure(null, "桌", "˙ㄗ");
        RubyAnnotation dot = neutralElements[0].Ruby!.Value;
        float thin = BaseSize / 15f;

        AssertThat(dot.Glyphs![0].Advance).OverrideFailureMessage(
            $"the neutral tone takes {dot.Glyphs[0].Advance:F3}px of the reading instead of {thin:F3}px")
            .IsEqual(thin);

        AssertThat(Math.Abs(dot.Width - (thin + dot.Glyphs[1].Advance)) < 0.01f).OverrideFailureMessage(
            $"the reading is {dot.Width:F3}px long while its thin cell plus a symbol is "
            + $"{thin + dot.Glyphs[1].Advance:F3}px").IsTrue();
    }

    /// <summary>
    /// Assert that an annotation reports the ink its band has to hold, measured from its own pieces.
    /// </summary>
    /// <param name="ruby">Annotation the layout measured.</param>
    /// <param name="vertical">Whether the annotation is set down a column rather than along the line.</param>
    /// <param name="what">What this annotation is, for a failure message.</param>
    private static void AssertInkExtentMatchesTheGlyphs(MeasuredRuby ruby, bool vertical, string what)
    {
        float ink = 0f;

        foreach (RubyPiece piece in ruby.Pieces)
        {
            (float left, float top, float right, float bottom) = PieceInk(piece.Glyphs, ruby.FontSize, vertical);

            ink = Math.Max(ink, vertical ? right - left : bottom - top);
        }

        float expected = Math.Max(ink, ruby.Ascent + ruby.Descent);

        AssertThat(Math.Abs(ruby.InkExtent - expected) < 0.01f).OverrideFailureMessage(
            $"{what}: the annotation reports {ruby.InkExtent:F3}px of room while its glyphs leave {ink:F3}px of ink "
            + $"and its font's ascent plus descent is {ruby.Ascent + ruby.Descent:F3}px").IsTrue();

        AssertThat(ruby.InkExtent > 0f).OverrideFailureMessage(
            $"{what}: the annotation reports no room at all for its ink").IsTrue();
    }

    /// <summary>
    /// Ink box of one annotation piece, in the frame the piece is drawn in: from the column's own line and the piece's
    /// start when it runs down a column, from the pen and the baseline when it runs along a line. The box is derived
    /// here from the glyphs the layout published - their own outlines at the size the annotation was shaped at, moved
    /// by the shaper's offsets, with the pen walking their advances - so an assertion about the ink is about the ink.
    /// </summary>
    /// <param name="glyphs">Shaped glyphs of the piece.</param>
    /// <param name="fontSize">Size they are drawn at.</param>
    /// <param name="vertical">Whether the piece is set down a column.</param>
    /// <returns>The ink box, all zeros when nothing could be measured.</returns>
    private static (float Left, float Top, float Right, float Bottom) PieceInk(
        IReadOnlyList<Glyph> glyphs, float fontSize, bool vertical)
    {
        float left = 0f;
        float top = 0f;
        float right = 0f;
        float bottom = 0f;
        float pen = 0f;
        bool any = false;

        foreach (Glyph glyph in glyphs)
        {
            if (glyph.Id <= ushort.MaxValue
                && FontCatalog.Shared.TryGetTypeface(glyph.FontId, out SKTypeface? typeface) && typeface is not null)
            {
                using var font = new SKFont(typeface, fontSize);
                using SKPath? path = font.GetGlyphPath((ushort)glyph.Id);

                if (path is not null)
                {
                    SKRect bounds = path.Bounds;
                    float x = (vertical ? 0f : pen) + glyph.OffsetX;
                    float y = vertical ? pen - glyph.OffsetY : glyph.OffsetY;

                    if (!any)
                    {
                        left = x + bounds.Left;
                        right = x + bounds.Right;
                        top = y + bounds.Top;
                        bottom = y + bounds.Bottom;
                        any = true;
                    }
                    else
                    {
                        left = Math.Min(left, x + bounds.Left);
                        right = Math.Max(right, x + bounds.Right);
                        top = Math.Min(top, y + bounds.Top);
                        bottom = Math.Max(bottom, y + bounds.Bottom);
                    }
                }
            }

            pen += glyph.Advance;
        }

        return (left, top, right, bottom);
    }

    /// <summary>
    /// Lay out one annotated character and hand back both halves of the pipeline's answer: what the compile phase
    /// measured for the annotation - its pieces and the room their ink needs - and the elements the layout produced
    /// from it. A plain character follows so the line has something that never moves.
    /// </summary>
    /// <param name="languageTag">Language the document declares, or null for one that declares none.</param>
    /// <param name="baseText">The character being annotated.</param>
    /// <param name="reading">Its reading, at clreq §5.5.3.2's 3:10 ratio.</param>
    /// <param name="writingMode">Writing mode to lay the line out in.</param>
    /// <returns>The prepared content and the laid-out elements.</returns>
    private static (PreparedContent Prepared, List<LayoutElement> Elements) LayoutWithMeasure(
        string? languageTag, string baseText, string reading, WritingMode writingMode = WritingMode.HorizontalTb)
    {
        // A document that declares no language is laid out by the default profile, which is what an empty tag names.
        DrawElement[] elements = [Bopomofo(baseText, reading), Text("後")];

        return LayoutOneParagraph(elements, languageTag ?? string.Empty, writingMode);
    }

    /// <summary>
    /// Ink box of one glyph of an annotation set along a line, in content coordinates: the annotation reads from its
    /// own origin along the line, so the pen walks the glyph advances and the shaper's offsets are measured from the
    /// baseline the annotation was placed on.
    /// </summary>
    /// <param name="ruby">Annotation to measure.</param>
    /// <param name="glyphIndex">Index of the glyph in its run.</param>
    /// <returns>The ink box in content coordinates, or the glyph's pen when nothing can be measured.</returns>
    private static (float Left, float Top, float Right, float Bottom) LineInkOf(RubyAnnotation ruby, int glyphIndex)
    {
        float pen = ruby.X;

        for (int i = 0; i < glyphIndex; i++)
            pen += ruby.Glyphs![i].Advance;

        Glyph glyph = ruby.Glyphs![glyphIndex];

        if (!FontCatalog.Shared.TryGetTypeface(glyph.FontId, out SKTypeface? typeface) || typeface is null)
            return (pen, ruby.BaselineY, pen, ruby.BaselineY);

        using var font = new SKFont(typeface, ruby.FontSize);
        using SKPath? path = font.GetGlyphPath((ushort)glyph.Id);

        if (path is null)
            return (pen, ruby.BaselineY, pen, ruby.BaselineY);

        SKRect bounds = path.Bounds;
        float x = pen + glyph.OffsetX;
        float y = ruby.BaselineY + glyph.OffsetY;

        return (x + bounds.Left, y + bounds.Top, x + bounds.Right, y + bounds.Bottom);
    }

    /// <summary>
    /// A paragraph that carries beside-set annotations keeps the space the annotation sits in for <em>every</em> of its
    /// characters: clreq §5.5.3.2's note asks for at least half a character between the base characters, and asks for
    /// the characters without an annotation - punctuation, Western words and the spaces of a first-line indent - to
    /// keep the same space, which is what puts the whole paragraph on a grid.
    /// <para>
    /// Nothing else moves: a paragraph that carries no annotation is measured exactly as before, a charactter that
    /// carries one is not given a second space, and vertical writing keeps its own rule (the annotation lives in the
    /// line gap there, which is the other note under the same clause).
    /// </para>
    /// </summary>
    [TestCase]
    public void AParagraphWithAnnotationsKeepsTheGridForEveryCharacter()
    {
        // One paragraph, one annotated character and one plain one, so the two can be compared in one layout.
        DrawElement annotated = Bopomofo("今", "ㄐㄧㄣ");
        DrawElement plain = Text("天");
        float baseSize = BaseSize;
        float half = baseSize * 0.5f;

        (_, List<LayoutElement> grid) = LayoutOneParagraph([annotated, plain], "zh-Hant", WritingMode.HorizontalTb);

        AssertThat(Math.Abs(grid[0].Size.X - (baseSize + half)) < 0.01f).OverrideFailureMessage(
            $"the annotated character is {grid[0].Size.X:F3}px wide; the annotation's own room is half an em on top "
            + $"of the character").IsTrue();

        AssertThat(Math.Abs(grid[1].Size.X - (baseSize + half)) < 0.01f).OverrideFailureMessage(
            $"the character without a reading is {grid[1].Size.X:F3}px wide instead of {baseSize + half:F3}px: the "
            + "grid space does not hold for the characters that carry no annotation").IsTrue();

        // Punctuation is a character like any other on the grid (the note names it).
        (_, List<LayoutElement> withStop) = LayoutOneParagraph(
            [Bopomofo("今", "ㄐㄧㄣ"), Text("。")], "zh-Hant", WritingMode.HorizontalTb);

        AssertThat(Math.Abs(withStop[1].Size.X - (baseSize + half)) < 0.01f).OverrideFailureMessage(
            $"the full stop is {withStop[1].Size.X:F3}px wide, so punctuation is not on the grid").IsTrue();

        // A paragraph with no annotation at all is left alone.
        (_, List<LayoutElement> unannotated) = LayoutOneParagraph([Text("今"), Text("天")], "zh-Hant", WritingMode.HorizontalTb);

        AssertThat(Math.Abs(unannotated[1].Size.X - baseSize) < 0.01f).OverrideFailureMessage(
            $"a paragraph with no annotation widened its characters to {unannotated[1].Size.X:F3}px")
            .IsTrue();

        // A first-line indent counts in the same grid cells: two characters of indent are three cells wide, which is
        // the convention's own example of the characters the space has to hold for (clreq §5.5.3.2's note).
        (_, List<LayoutElement> indented) = LayoutOneParagraph(
            [Bopomofo("今", "ㄐㄧㄣ"), Text("天")], "zh-Hant", WritingMode.HorizontalTb, firstLineIndent: 2);

        AssertThat(Math.Abs(indented[0].Position.X - (baseSize * 3f)) < 0.01f).OverrideFailureMessage(
            $"a two-character indent of a grid paragraph starts at {indented[0].Position.X:F3}px instead of "
            + $"{baseSize * 3f:F3}px").IsTrue();

        // ... while a paragraph with no annotation keeps its indent in plain ems.
        (_, List<LayoutElement> plainIndent) = LayoutOneParagraph(
            [Text("今"), Text("天")], "zh-Hant", WritingMode.HorizontalTb, firstLineIndent: 2);

        AssertThat(Math.Abs(plainIndent[0].Position.X - (baseSize * 2f)) < 0.01f).OverrideFailureMessage(
            $"a two-character indent of a plain paragraph starts at {plainIndent[0].Position.X:F3}px instead of "
            + $"{baseSize * 2f:F3}px").IsTrue();

        // Vertical writing keeps the line gap rule instead: the columns are as wide as they were.
        (_, List<LayoutElement> vertical) = LayoutOneParagraph([annotated, plain], "zh-Hant", WritingMode.VerticalRl);

        AssertThat(Math.Abs(vertical[1].Size.Y - baseSize) < 0.01f).OverrideFailureMessage(
            $"a vertical paragraph put its characters on a horizontal grid ({vertical[1].Size.Y:F3}px)")
            .IsTrue();
    }

    /// <summary>
    /// A Western word is one item on the grid: its letters keep their own spacing and the half-character space goes at
    /// the word's boundary (clreq §5.5.3.2's note lists Western words among the things that keep the same space - the
    /// space, not a space per letter).
    /// </summary>
    [TestCase]
    public void AWesternWordTakesOneGridSpaceAndKeepsItsOwnLetters()
    {
        float half = BaseSize * 0.5f;

        (_, List<LayoutElement> elements) = LayoutOneParagraph(
            [Bopomofo("今", "ㄐㄧㄣ"), Text("Godot")], "zh-Hant", WritingMode.HorizontalTb);

        float box = 0f;
        float letters = 0f;
        int parts = 0;

        foreach (LayoutElement element in elements)
        {
            if (element.SourceIndex != 1)
                continue;

            box += element.Size.X;
            letters += element.GlyphRun?.Width ?? element.Size.X;
            parts++;
        }

        AssertThat(parts).OverrideFailureMessage("the Western word produced no element").IsGreater(0);

        AssertThat(letters > half * 2f).OverrideFailureMessage(
            $"the word's letters measure {letters:F3}px, which is not enough for this case to tell one grid space "
            + "from one per letter").IsTrue();

        AssertThat(Math.Abs(box - (letters + half)) < 0.01f).OverrideFailureMessage(
            $"the word spans {box:F3}px while its letters measure {letters:F3}px: the grid space went between the "
            + "letters instead of at the word's end").IsTrue();
    }

    /// <summary>
    /// An annotation never comes apart from the character it annotates: a break may not leave a reading at the head of
    /// a line, because the reading follows its character and not the other way round (clreq §5.5.3.5's separation
    /// prohibition). In this engine the reading is geometry on the character's own element rather than a line item, so
    /// what the case checks is that the layout keeps it that way: no line starts with an annotation, and every reading
    /// lies within the line of the character it belongs to.
    /// </summary>
    [TestCase]
    public void AnAnnotationNeverStartsALineWithoutItsCharacter()
    {
        DrawElement[] elements =
        [
            Bopomofo("注", "ㄓㄨˋ"),
            Text("音標注的排版測試文字要夠長才能斷行"),
        ];

        using var engine = new TypographyEngine(new TypographySettings
        {
            MaxWidth = 120f,
            MaxHeight = 240f,
            LanguageTag = "zh-Hant",
            FirstLineIndent = 0,
            Alignment = TextAlignment.Left,
        });

        List<LayoutLine> lines = engine.PrepareAndLayout(elements, out _);

        AssertThat(lines.Count).OverrideFailureMessage(
            "the sample fits on one line, so nothing about a break is being checked").IsGreater(1);

        int readings = 0;

        foreach (LayoutLine line in lines)
        {
            foreach (LayoutElement element in line.Elements)
            {
                if (element.Ruby is not { } annotation)
                    continue;

                readings++;

                // A reading set as a column is placed from its own start down its character's extent, so this is the
                // box it occupies; it has to be inside the box of the line its character is on. A reading the break
                // had left behind would be drawn on another line - above this one - and be caught here.
                float top = annotation.BaselineY;
                float bottom = annotation.BaselineY + annotation.Width;

                AssertThat(top >= line.Y - 0.01f && bottom <= line.Y + line.Height + 0.01f).OverrideFailureMessage(
                    $"a reading of '{element.Text}' spans y=[{top:F3},{bottom:F3}] while its own line is "
                    + $"[{line.Y:F3},{line.Y + line.Height:F3}]: the break separated the reading from its character")
                    .IsTrue();
            }
        }

        AssertThat(readings).OverrideFailureMessage(
            "the annotated character produced no reading at all").IsGreater(0);
    }

    /// <summary>
    /// Two neighbouring annotations keep the gap their language asks for: clreq §5.5.4.1 wants at least the width of
    /// a Western word space - about a quarter of a character - between two adjacent annotations, and allows them to
    /// reach over the neighbouring base characters to get it, which is why the room goes into the base text.
    /// <para>
    /// The engine caps how far it will spread a paragraph for it (the convention states a minimum, not a limit, and
    /// its own text notes that publications usually fail to keep the gap at all), so the case states the amount it
    /// expects rather than only the resulting gap. A language whose convention states no such gap - Japanese, whose
    /// 熟語ルビ rule is about annotations borrowing room, not about a space between them - is left alone.
    /// </para>
    /// </summary>
    [TestCase]
    public void NeighbouringAnnotationsKeepTheGapTheirLanguageAsksFor()
    {
        // Two annotated characters, the second one plain, so the run's own base can be compared with an unannotated
        // layout of the same text.
        DrawElement[] annotated =
        [
            RubyOf("注", "zhù"),
            RubyOf("音", "yīn"),
            Text("的"),
        ];

        DrawElement[] plain = [Text("注"), Text("音"), Text("的")];

        (_, List<LayoutElement> withGaps) = LayoutParagraph(annotated, "zh-Hans");
        (_, List<LayoutElement> without) = LayoutParagraph(plain, "zh-Hans");

        float baseSize = BaseSize;
        float wanted = baseSize * 0.25f;
        float cap = baseSize * 0.5f;

        // The gap the two annotations would have without the rule: their own widths, and the distance between the
        // characters they are centred on - taken from the unannotated layout, because the annotated one has already
        // been widened by the rule this case is about.
        LayoutElement first = withGaps[0];
        LayoutElement second = withGaps[1];
        float firstAnnotation = first.Ruby!.Value.Width;
        float secondAnnotation = second.Ruby!.Value.Width;
        float distance = (without[1].Position.X + (without[1].Size.X * 0.5f))
                         - (without[0].Position.X + (without[0].Size.X * 0.5f));
        float gap = distance - ((firstAnnotation + secondAnnotation) * 0.5f);
        float expected = Math.Min(MathF.Max(0f, (wanted - gap) * 2f), cap);

        AssertThat(gap < wanted).OverrideFailureMessage(
            $"the two annotations are already {gap:F3}px apart, so this case does not exercise the rule").IsTrue();

        AssertThat(expected > 0f).IsTrue();

        // Widening the character moves the piece centred on it by half and everything after it by the whole, so the
        // base grows by twice the shortfall, capped - and it grows the left character of the pair, which is the one
        // whose annotation would otherwise reach into its neighbour.
        float grew = withGaps[0].Size.X - without[0].Size.X;

        AssertThat(Math.Abs(grew - expected) < 0.01f).OverrideFailureMessage(
            $"the first character grew by {grew:F3}px while the rule asks for {expected:F3}px").IsTrue();

        AssertThat(Math.Abs(withGaps[1].Size.X - without[1].Size.X) < 0.01f).OverrideFailureMessage(
            $"the second character grew by {withGaps[1].Size.X - without[1].Size.X:F3}px: the room belongs between "
            + "the two, not inside the one that follows").IsTrue();

        float after = (second.Position.X + (second.Size.X * 0.5f)) - (first.Position.X + (first.Size.X * 0.5f))
                      - ((firstAnnotation + secondAnnotation) * 0.5f);

        AssertThat(Math.Abs(after - Math.Min(wanted, gap + (expected * 0.5f))) < 0.01f).OverrideFailureMessage(
            $"the annotations ended up {after:F3}px apart; the rule asks for {wanted:F3}px and the room this layout "
            + $"was given moves them {expected * 0.5f:F3}px further apart").IsTrue();

        AssertThat(after > gap).OverrideFailureMessage(
            $"the gap did not grow ({gap:F3}px to {after:F3}px)").IsTrue();

        // Japanese states no such gap, so the same content is untouched by the rule.
        (_, List<LayoutElement> japanese) = LayoutParagraph(
            [RubyOf("注", "zhù"), RubyOf("音", "yīn"), Text("的")], "ja");

        AssertThat(Math.Abs(japanese[0].Size.X - BaseSize) < 0.01f).OverrideFailureMessage(
            $"a Japanese paragraph widened an annotated character to {japanese[0].Size.X:F3}px, so the Chinese "
            + "convention's gap leaked into a language that states none").IsTrue();
    }

    /// <summary>
    /// Lay out one paragraph of the given elements and hand back what the compile phase measured with the elements
    /// themselves, which is what a rule about a paragraph's own spacing has to be checked against.
    /// </summary>
    /// <param name="elements">The paragraph's elements.</param>
    /// <param name="languageTag">Language the paragraph declares.</param>
    /// <returns>The prepared content and the laid-out elements.</returns>
    private static (PreparedContent Prepared, List<LayoutElement> Elements) LayoutParagraph(
        DrawElement[] elements, string languageTag) =>
        LayoutOneParagraph(elements, languageTag, WritingMode.HorizontalTb);

    /// <summary>One character with a mono annotation, at the annotation ratio of half the base size.</summary>
    /// <param name="baseText">The character being annotated.</param>
    /// <param name="reading">Its reading.</param>
    /// <returns>The element, ready for the engine.</returns>
    private static DrawElement RubyOf(string baseText, string reading) => new()
    {
        Type = DrawElement.ElementType.Text,
        Text = baseText,
        Font = ThemeDB.FallbackFont,
        FontSize = (int)BaseSize,
        Color = new Color(0.1f, 0.1f, 0.1f),
        Ruby = new RubySpec
        {
            Text = reading,
            Distribution = RubyDistribution.Mono,
        },
    };

    /// <summary>
    /// A line never gets shorter than the request's minimum line height, and the text stays centred in the taller
    /// line: the difference is split evenly above and below it (the half-leading CSS's <c>line-height</c> describes).
    /// A line whose own content already needs more room keeps that room, so the value is a floor rather than a height.
    /// </summary>
    [TestCase]
    public void ALineNeverGetsShorterThanTheRequestedLineHeight()
    {
        var element = new DrawElement
        {
            Type = DrawElement.ElementType.Text,
            Text = "一行",
            Font = ThemeDB.FallbackFont,
            FontSize = (int)BaseSize,
            Color = new Color(0.1f, 0.1f, 0.1f),
        };

        DrawElement[] elements = [element];

        (float natural, float naturalBaseline) = LayOutLineHeight(elements, 0f);
        (float floored, float flooredBaseline) = LayOutLineHeight(elements, 40f);

        AssertThat(Math.Abs(floored - 40f) < 0.01f).OverrideFailureMessage(
            $"the line is {floored:F3}px tall with a 40px minimum line height").IsTrue();

        AssertThat(Math.Abs((naturalBaseline + ((40f - natural) * 0.5f)) - flooredBaseline) < 0.01f)
            .OverrideFailureMessage(
                $"the baseline moved from {naturalBaseline:F3} to {flooredBaseline:F3}: the room the floor added "
                + "belongs half above and half below the text").IsTrue();

        // A floor below the line's own height changes nothing.
        (float lower, float lowerBaseline) = LayOutLineHeight(elements, natural * 0.5f);

        AssertThat(Math.Abs(lower - natural) < 0.01f && Math.Abs(lowerBaseline - naturalBaseline) < 0.01f)
            .OverrideFailureMessage($"a minimum of {natural * 0.5f:F3}px changed a {natural:F3}px line").IsTrue();

        // A band that needs more than the floor keeps the room it needs: an interlinear annotation grows the line,
        // and the floor must not cut that room back.
        var annotated = new DrawElement
        {
            Type = DrawElement.ElementType.Text,
            Text = "東京",
            Font = ThemeDB.FallbackFont,
            FontSize = (int)BaseSize,
            Color = new Color(0.1f, 0.1f, 0.1f),
            Ruby = new RubySpec { Text = "とうきょう", Distribution = RubyDistribution.Group },
        };

        (float banded, _) = LayOutLineHeight([annotated], 24f, "ja");

        AssertThat(banded > 24f).OverrideFailureMessage(
            $"a Japanese annotation fitted into a {banded:F3}px line, so the floor overrode the band it needs")
            .IsTrue();
    }

    /// <summary>Lay out one line of the given elements and report its height and its first baseline.</summary>
    /// <param name="elements">Elements of the line.</param>
    /// <param name="lineHeight">Minimum line height the request asks for.</param>
    /// <param name="languageTag">Language the request declares.</param>
    /// <returns>The line's height and the baseline of its first text element.</returns>
    private static (float Height, float Baseline) LayOutLineHeight(
        DrawElement[] elements, float lineHeight, string languageTag = "zh-Hant")
    {
        using var engine = new TypographyEngine(new TypographySettings
        {
            MaxWidth = 240f,
            MaxHeight = 240f,
            LanguageTag = languageTag,
            FirstLineIndent = 0,
            Alignment = TextAlignment.Left,
            LineHeight = lineHeight,
        });

        List<LayoutLine> lines = engine.PrepareAndLayout(elements, out _);
        float baseline = 0f;

        foreach (LayoutElement element in engine.GetLayoutElements(elements))
        {
            if (element.Type == DrawElement.ElementType.Text)
            {
                baseline = element.BaselineY;
                break;
            }
        }

        return (lines[0].Height, baseline);
    }

    /// <summary>One character with a mono Bopomofo annotation at clreq §5.5.3.2's 3:10 ratio.</summary>
    /// <param name="baseText">The character being annotated.</param>
    /// <param name="reading">Its Bopomofo reading.</param>
    /// <returns>The element, ready for the engine.</returns>
    private static DrawElement Bopomofo(string baseText, string reading) => new()
    {
        Type = DrawElement.ElementType.Text,
        Text = baseText,
        Font = ThemeDB.FallbackFont,
        FontSize = (int)BaseSize,
        Color = new Color(0.1f, 0.1f, 0.1f),
        Ruby = new RubySpec
        {
            Text = reading,
            Distribution = RubyDistribution.Mono,
            SizeRatio = 0.3f,
        },
    };

    /// <summary>
    /// Lay out one paragraph of the given elements, and hand back both what the compile phase measured - the annotation
    /// pieces among it - and the elements the layout produced.
    /// </summary>
    /// <param name="elements">The paragraph's elements.</param>
    /// <param name="languageTag">Language the paragraph declares.</param>
    /// <param name="writingMode">Writing mode to lay it out in.</param>
    /// <param name="firstLineIndent">First-line indent the paragraph asks for, in characters.</param>
    /// <returns>The prepared content and the laid-out elements.</returns>
    private static (PreparedContent Prepared, List<LayoutElement> Elements) LayoutOneParagraph(
        DrawElement[] elements, string languageTag, WritingMode writingMode, int firstLineIndent = 0)
    {
        using var engine = new TypographyEngine(new TypographySettings
        {
            MaxWidth = 240f,
            MaxHeight = 240f,
            WritingMode = writingMode,
            LanguageTag = languageTag,
            FirstLineIndent = firstLineIndent,
            Alignment = TextAlignment.Left,
        });

        PreparedContent prepared = engine.Prepare(elements);
        engine.Layout(prepared, out _);

        return (prepared, engine.GetLayoutElements(elements));
    }

    /// <summary>
    /// The inter-character spacing of a jukugo run is not stretched by justification: the run and its base characters
    /// are not the subject of that expansion (jlreq §3.3.7's note), because the room between them was already settled
    /// by the annotations they carry. A line that has to grow therefore grows in its other gaps - between the
    /// characters around the run, or in its Latin spaces.
    /// </summary>
    [TestCase]
    public void AJustifiedLineDoesNotStretchTheSpacingInsideAnAnnotatedRun()
    {
        // The same text twice: once with a group annotation over the first three characters, once without.
        (float annotated, float plain) = (GapInsideRun(Ruby("東京名", RubyDistribution.Group)), GapInsideRun(null));

        AssertThat(annotated).OverrideFailureMessage(
            $"a justified line stretched the spacing inside an annotated run by {annotated:F3}px").IsEqual(0f);

        AssertThat(plain > 0.5f).OverrideFailureMessage(
            "the control line's inter-character spacing was not stretched either, so this case cannot tell the two "
            + "apart").IsTrue();
    }

    /// <summary>
    /// How much a justified line added to the inter-character spacing of its first three characters.
    /// </summary>
    /// <param name="first">The annotated element, or null for the plain control.</param>
    /// <returns>The room added between the first two of them, in pixels.</returns>
    private static float GapInsideRun(DrawElement? first)
    {
        var elements = new List<DrawElement>();

        if (first is { } annotated)
            elements.Add(annotated);

        elements.Add(Text("東京名"));
        elements.Add(Text("のあとがきを長く書いて行を伸ばす"));

        DrawElement[] source = [.. elements];

        // Justified, so the line is stretched to the measure it was given - and the measure is chosen so that the
        // first line has room left to stretch into rather than ending exactly at its edge.
        using var engine = new TypographyEngine(new TypographySettings
        {
            MaxWidth = 232f,
            LanguageTag = "ja",
            FirstLineIndent = 0,
            Alignment = TextAlignment.Justify,
        });

        engine.PrepareAndLayout(source, out _);

        List<LayoutElement> laidOut = engine.GetLayoutElements(source);
        var ofRun = new List<LayoutElement>();

        foreach (LayoutElement element in laidOut)
        {
            // The run is the first source element in both layouts: the annotated one when there is one, the plain text
            // of the same three characters otherwise.
            if (element.SourceIndex == 0 && element.GlyphRun is not null)
                ofRun.Add(element);
        }

        AssertThat(ofRun.Count).IsEqual(3);

        // Justification grows the box of the left character of each pair it stretches, so how much room the run was
        // given shows up as the first character's box being wider than the character it holds.
        return MathF.Max(0f, ofRun[0].Size.X - BaseSize);
    }

    // ── Helpers ──

    /// <summary>Base font size the fixtures are laid out at.</summary>
    private const float BaseSize = 16f;

    /// <summary>The writing modes a Bopomofo annotation is asked about in this suite.</summary>
    private static readonly WritingMode[] RubyWritingModes = [WritingMode.HorizontalTb, WritingMode.VerticalRl];

    /// <summary>
    /// Ink box of one glyph of a column annotation, in content coordinates.
    /// <para>
    /// The assertions about a tone mark are about where its stroke lands, and what the layout publishes for a column
    /// is exactly what a renderer draws from: the annotation's origin, its glyphs and their advances. The box is
    /// therefore derived here the way the renderer derives it - the glyph's own outline, moved by the shaper's
    /// offsets, with the pen walking the advances down the column - rather than read back out of the engine's own ink
    /// measurement, which would make the assertion an echo of the code under test.
    /// </para>
    /// </summary>
    /// <param name="ruby">Annotation to measure.</param>
    /// <param name="glyphIndex">Index of the glyph in its run.</param>
    /// <returns>The ink box in content coordinates, or a point at the pen when nothing can be measured.</returns>
    private static (float Left, float Top, float Right, float Bottom) ColumnInkOf(RubyAnnotation ruby, int glyphIndex)
    {
        float pen = ruby.BaselineY;

        for (int i = 0; i < glyphIndex; i++)
            pen += ruby.Glyphs![i].Advance;

        Glyph glyph = ruby.Glyphs![glyphIndex];

        if (!FontCatalog.Shared.TryGetTypeface(glyph.FontId, out SKTypeface? typeface) || typeface is null)
            return (pen, pen, pen, pen);

        using var font = new SKFont(typeface, ruby.FontSize);
        using SKPath? path = font.GetGlyphPath((ushort)glyph.Id);

        if (path is null)
            return (pen, pen, pen, pen);

        // Down a column the pen does not move across it, and the shaper's vertical origin reports the offset negated:
        // the drawable baseline sits that far below the pen.
        SKRect bounds = path.Bounds;
        float x = ruby.X + glyph.OffsetX;
        float y = pen - glyph.OffsetY;

        return (x + bounds.Left, y + bounds.Top, x + bounds.Right, y + bounds.Bottom);
    }

    private sealed record LayoutResult(
        List<LayoutElement> Elements,
        float LineHeight,
        float FirstTextBaseline,
        EmphasisMarkGeometry? Marquee);

    private static DrawElement Ruby(string baseText, RubyDistribution distribution) => new()
    {
        Type = DrawElement.ElementType.Text,
        Text = baseText,
        Font = ThemeDB.FallbackFont,
        FontSize = 16,
        Color = new Color(0.1f, 0.1f, 0.1f),
        Ruby = new RubySpec { Text = "とうきょう", Distribution = distribution },
    };

    /// <summary>An element carrying a jukugo reading, at the size the spacing cases are measured at.</summary>
    /// <param name="baseText">Base text of the run.</param>
    /// <param name="reading">Its reading, one piece per base character.</param>
    /// <returns>The element to lay out.</returns>
    private static DrawElement Jukugo(string baseText, string reading) =>
        Annotated(baseText, reading, RubyDistribution.Jukugo);

    /// <summary>An element carrying a reading with the distribution the caller asks for.</summary>
    /// <param name="baseText">Base text of the run.</param>
    /// <param name="reading">Its reading.</param>
    /// <param name="distribution">How the reading is spread over the base text.</param>
    /// <returns>The element to lay out.</returns>
    private static DrawElement Annotated(string baseText, string reading, RubyDistribution distribution) => new()
    {
        Type = DrawElement.ElementType.Text,
        Text = baseText,
        Font = ThemeDB.FallbackFont,
        FontSize = 16,
        Color = new Color(0.1f, 0.1f, 0.1f),
        Ruby = new RubySpec { Text = reading, Distribution = distribution },
    };

    /// <summary>
    /// The annotation pieces one character at a time, in cluster order, for a base text carrying a reading.
    /// </summary>
    /// <param name="baseText">Base text of the run.</param>
    /// <param name="reading">Its reading.</param>
    /// <param name="distribution">How the reading is spread over the base text.</param>
    /// <returns>Each character's piece text.</returns>
    private static string PiecesOf(string baseText, string reading, RubyDistribution distribution)
    {
        List<LayoutElement> laidOut = LayOutJapanese([Annotated(baseText, reading, distribution)]);
        var pieces = new List<string>();

        foreach (LayoutElement element in laidOut)
        {
            if (element.Ruby is { } ruby)
                pieces.Add(ruby.Text);
        }

        return string.Join("|", pieces);
    }

    /// <summary>
    /// Lay out one left-aligned Japanese paragraph wide enough to hold it on one line, so the room a reading took
    /// can be read off the gaps between neighbouring characters.
    /// </summary>
    /// <param name="elements">Elements of the paragraph.</param>
    /// <returns>The laid-out elements, in cluster order.</returns>
    private static List<LayoutElement> LayOutJapanese(DrawElement[] elements)
    {
        using var engine = new TypographyEngine(new TypographySettings
        {
            MaxWidth = 400f,
            LanguageTag = "ja",
            FirstLineIndent = 0,
            Alignment = TextAlignment.Left,
        });

        engine.PrepareAndLayout(elements, out _);
        return engine.GetLayoutElements(elements);
    }

    /// <summary>
    /// How far the readings of a run reach into each other, in pixels, measured on the box each reading was given:
    /// zero or less means neighbours, which is what a run that was given room looks like.
    /// </summary>
    /// <param name="elements">Elements of the run, in cluster order.</param>
    /// <returns>The worst overlap in pixels; 0 when no two readings meet.</returns>
    private static float ReadingOverlap(List<LayoutElement> elements)
    {
        float worst = 0f;
        float previousEnd = float.NaN;

        foreach (LayoutElement element in elements)
        {
            if (element.Ruby is not { } ruby)
                continue;

            if (!float.IsNaN(previousEnd))
                worst = MathF.Max(worst, previousEnd - ruby.X);

            previousEnd = ruby.X + ruby.Width;
        }

        return worst;
    }

    /// <summary>
    /// Gap between two neighbouring characters as they are drawn: the distance from where the first one's glyphs end
    /// to where the second one's box starts. The glyph run's own width is what a character's advance is before any
    /// line adjustment, so the difference is the inter-character space the layout added.
    /// </summary>
    /// <param name="left">Character in front.</param>
    /// <param name="right">Character behind it.</param>
    /// <returns>The gap in pixels.</returns>
    private static float GapBetween(LayoutElement left, LayoutElement right) =>
        right.Position.X - (left.Position.X + (left.GlyphRun?.Width ?? left.Size.X));

    private static DrawElement Text(string text) => new()
    {
        Type = DrawElement.ElementType.Text,
        Text = text,
        Font = ThemeDB.FallbackFont,
        FontSize = (int)BaseSize,
        Color = new Color(0.1f, 0.1f, 0.1f),
    };

    /// <summary>The ruby placement a language's profile asks for.</summary>
    /// <param name="languageTag">Tag to resolve, or null for a document that declares none.</param>
    /// <returns>The placement in effect.</returns>
    private static RubyPlacement PlacementOf(string? languageTag) => ResolvedOf(languageTag).RubyPlacement;

    /// <summary>The annotation orientation a language's profile asks for.</summary>
    /// <param name="languageTag">Tag to resolve, or null for a document that declares none.</param>
    /// <returns>The orientation in effect.</returns>
    private static RubyOrientation OrientationOf(string? languageTag) => ResolvedOf(languageTag).RubyOrientation;

    /// <summary>
    /// Effective parameters of a request that declares one language and nothing else: the merged answer is what
    /// the pipeline reads, so it is what a language's decision has to show up in.
    /// </summary>
    /// <param name="languageTag">Tag to resolve, or null for a document that declares none.</param>
    /// <returns>The resolved parameters.</returns>
    private static ResolvedTypography ResolvedOf(string? languageTag) =>
        LanguageProfileRegistry.Shared.Resolve(new TypographySettings
        {
            MaxWidth = 240f,
            LanguageTag = languageTag,
        });

    /// <summary>
    /// Lay out one character with (or without) a mono annotation, at clreq §5.5.3.2's 3:10 ratio, followed by a
    /// plain character so the line has a character that never moves.
    /// </summary>
    /// <param name="languageTag">Language the paragraph declares.</param>
    /// <param name="baseText">The character being annotated.</param>
    /// <param name="bopomofo">Its reading, or null for the same text without an annotation.</param>
    /// <param name="writingMode">Writing mode to lay the line out in.</param>
    /// <returns>The laid-out elements and the height of the line they are on.</returns>
    private static (List<LayoutElement> Elements, float LineHeight) LayOutOne(
        string languageTag, string baseText, string? bopomofo, WritingMode writingMode = WritingMode.HorizontalTb)
    {
        DrawElement element = new()
        {
            Type = DrawElement.ElementType.Text,
            Text = baseText,
            Font = ThemeDB.FallbackFont,
            FontSize = (int)BaseSize,
            Color = new Color(0.1f, 0.1f, 0.1f),
            Ruby = bopomofo is null
                ? null
                : new RubySpec
                {
                    Text = bopomofo,
                    Distribution = RubyDistribution.Mono,
                    SizeRatio = 0.3f,
                },
        };

        DrawElement[] elements = [element, Text("後")];

        using var engine = new TypographyEngine(new TypographySettings
        {
            MaxWidth = 240f,
            MaxHeight = 240f,
            WritingMode = writingMode,
            LanguageTag = languageTag,
            FirstLineIndent = 0,
            Alignment = TextAlignment.Left,
        });

        List<LayoutLine> lines = engine.PrepareAndLayout(elements, out _);
        return (engine.GetLayoutElements(elements), lines[0].Height);
    }

    private static LayoutResult LayOut(DrawElement? ruby, string languageTag)
    {
        var elements = new List<DrawElement>();

        if (ruby is null)
            elements.Add(Text("振り仮名の中文"));
        else
        {
            elements.Add(ruby.Value);
            elements.Add(Text("の中文"));
        }

        using var engine = new TypographyEngine(new TypographySettings
        {
            MaxWidth = 240f,
            LanguageTag = languageTag,
            FirstLineIndent = 0,
            Alignment = TextAlignment.Left,
        });

        DrawElement[] source = [.. elements];
        List<LayoutLine> lines = engine.PrepareAndLayout(source, out _);
        List<LayoutElement> laidOut = engine.GetLayoutElements(source);
        float baseline = 0f;

        foreach (LayoutElement element in laidOut)
        {
            if (element.Type == DrawElement.ElementType.Text)
            {
                baseline = element.BaselineY;
                break;
            }
        }

        return new LayoutResult(laidOut, lines[0].Height, baseline, null);
    }

    /// <summary>Lay out the base text without any annotation, in the same shape as the annotated case.</summary>
    private static LayoutResult LayOutPlainBase()
    {
        DrawElement[] elements = [Text("東京"), Text("の中文")];

        using var engine = new TypographyEngine(new TypographySettings
        {
            MaxWidth = 240f,
            LanguageTag = "zh-Hans",
            FirstLineIndent = 0,
            Alignment = TextAlignment.Left,
        });

        List<LayoutLine> lines = engine.PrepareAndLayout(elements, out _);
        return new LayoutResult(engine.GetLayoutElements(elements), lines[0].Height, 0f, null);
    }

    private static LayoutResult LayOutEmphasis(string text, string languageTag)
    {
        DrawElement[] elements =
        [
            new DrawElement
            {
                Type = DrawElement.ElementType.Text,
                Text = text,
                Font = ThemeDB.FallbackFont,
                FontSize = 16,
                Color = new Color(0.1f, 0.1f, 0.1f),
                EmphasisMark = EmphasisMarkStyle.Dot,
            },
        ];

        using var engine = new TypographyEngine(new TypographySettings
        {
            MaxWidth = 240f,
            LanguageTag = languageTag,
            FirstLineIndent = 0,
            Alignment = TextAlignment.Left,
        });

        List<LayoutLine> lines = engine.PrepareAndLayout(elements, out _);
        List<LayoutElement> laidOut = engine.GetLayoutElements(elements);
        return new LayoutResult(laidOut, lines[0].Height, laidOut[0].BaselineY, laidOut[0].Emphasis);
    }

    /// <summary>First cluster index reported for a source element, or -1 when it has none.</summary>
    /// <param name="engine">Engine whose last layout is inspected.</param>
    /// <param name="elements">The full source array the layout was produced from.</param>
    /// <param name="sourceIndex">Source element to look for.</param>
    /// <returns>The cluster index of its first laid-out element.</returns>
    private static int FindFirstClusterOf(TypographyEngine engine, DrawElement[] elements, int sourceIndex)
    {
        foreach (LayoutElement laidOut in engine.GetLayoutElements(elements))
        {
            if (laidOut.SourceIndex == sourceIndex && laidOut.GlyphRun is not null)
                return laidOut.ClusterStart;
        }

        return -1;
    }

    private static void AssertThrows<TException>(Action action) where TException : Exception
    {
        try
        {
            action();
        }
        catch (TException)
        {
            return;
        }

        throw new InvalidOperationException($"expected {typeof(TException).Name}, but nothing was thrown");
    }
}
