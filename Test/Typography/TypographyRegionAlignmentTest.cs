namespace GodotNodeExtension.Tests.Typography;

using System.Collections.Generic;
using GdUnit4;
using Godot;
using GodotNodeExtension.Component.Typography.Core;
using GodotNodeExtension.Component.Typography.Core.Model;
using static GdUnit4.Assertions;

/// <summary>
/// Where the two kinds of self-drawn region sit: an inline one along the block axis (top, middle, bottom, on the
/// baseline) and a block one along the line (left, centre, right).
/// <para>
/// A caller that draws its own content still has to say where that content goes, and the two kinds ask in different
/// directions: an inline region shares its line with text, so its position is across the line; a block region stands
/// on a line of its own, so its position is along it. Both land in the element geometry the layout publishes, which is
/// what these cases read.
/// </para>
/// </summary>
[TestSuite]
[RequireGodotRuntime]
public class TypographyRegionAlignmentTest
{
    /// <summary>Font size the fixtures are laid out at.</summary>
    private const float FontSize = 16f;

    /// <summary>
    /// A block-level region goes where its own alignment says, along the line it stands on.
    /// </summary>
    [TestCase]
    public void ABlockRegionSitsWhereItsOwnAlignmentPutsIt()
    {
        foreach (BlockAlignment alignment in new[] { BlockAlignment.Left, BlockAlignment.Center, BlockAlignment.Right })
        {
            (LayoutElement block, LayoutLine line) = LayOutBlock(alignment);

            float lineLeft = line.LineLeft;
            float lineRight = line.LineRight;
            float expected = alignment switch
            {
                BlockAlignment.Center => lineLeft + ((lineRight - lineLeft - block.Size.X) * 0.5f),
                BlockAlignment.Right => lineRight - block.Size.X,
                _ => lineLeft,
            };

            AssertThat(Mathf.Abs(block.Position.X - expected) < 0.01f).OverrideFailureMessage(
                $"{alignment}: the region starts at {block.Position.X:F3} while the line spans "
                + $"[{lineLeft:F3},{lineRight:F3}] and the region is {block.Size.X:F3}px wide").IsTrue();

            AssertThat(block.BlockAlignment).OverrideFailureMessage(
                $"{alignment}: the element does not report the alignment it was asked for").IsEqual(alignment);
        }
    }

    /// <summary>
    /// The paragraph's alignment does not move a block region: the region states its own place, and a paragraph
    /// aligned to the right does not drag it there.
    /// </summary>
    [TestCase]
    public void ABlockRegionIgnoresTheParagraphsAlignment()
    {
        (LayoutElement block, LayoutLine line) = LayOutBlock(BlockAlignment.Left, TextAlignment.Right);

        AssertThat(Mathf.Abs(block.Position.X - line.LineLeft) < 0.01f).OverrideFailureMessage(
            $"the region starts at {block.Position.X:F3} while its own alignment is Left and the line starts at "
            + $"{line.LineLeft:F3}").IsTrue();
    }

    /// <summary>
    /// An inline region sits where its vertical alignment says: on the baseline, at the top of the line, in the middle
    /// of it, or at its bottom.
    /// </summary>
    [TestCase]
    public void AnInlineRegionSitsWhereItsVerticalAlignmentPutsIt()
    {
        const float height = 24f;

        (float baselineRelative, LayoutLine line) = LayOutInline(InlineVerticalAlignment.Baseline, height);

        // Baseline: the box' bottom edge is on the text baseline.
        AssertThat(Mathf.Abs(baselineRelative - 0f) < 0.01f).OverrideFailureMessage(
            $"a Baseline-aligned region's bottom edge is {baselineRelative:F3}px from the baseline").IsTrue();

        // Top: the box' top edge is at the line box' top, which the baseline sits an ascent below.
        (float topTop, _) = LayOutInline(InlineVerticalAlignment.Top, height);
        float ascent = TopCaseAscent();

        AssertThat(Mathf.Abs(topTop - (-ascent)) < 0.01f).OverrideFailureMessage(
            $"a Top-aligned region's top edge is {topTop:F3}px from the baseline while the line's ascent is "
            + $"{ascent:F3}px").IsTrue();

        // Middle: the box' centre sits on the middle of the text box, which is what "middle of the line" means for a
        // box that shares the line with text.
        (float middleCentre, LayoutLine middleLine) = LayOutInline(InlineVerticalAlignment.Middle, height);
        float textCentre = middleLine.Elements[0].Position.Y + (middleLine.Elements[0].Size.Y * 0.5f)
                           - middleLine.Elements[0].BaselineY;

        AssertThat(Mathf.Abs(middleCentre - textCentre) < 0.5f).OverrideFailureMessage(
            $"a Middle-aligned region's centre is {middleCentre:F3}px from the baseline while the text box' middle "
            + $"is {textCentre:F3}px").IsTrue();

        // Bottom: the box' bottom edge is at the line box' bottom, a descent below the baseline.
        (float bottomBottom, _) = LayOutInline(InlineVerticalAlignment.Bottom, height);
        float descent = BottomCaseDescent();

        AssertThat(Mathf.Abs(bottomBottom - descent) < 0.01f).OverrideFailureMessage(
            $"a Bottom-aligned region's bottom edge is {bottomBottom:F3}px from the baseline while the line's descent "
            + $"is {descent:F3}px").IsTrue();

        AssertThat(line.Height > 0f).IsTrue();
    }

    /// <summary>Lay out one block region with the given alignment and paragraph alignment.</summary>
    /// <param name="alignment">Alignment the region asks for.</param>
    /// <param name="paragraphAlignment">Alignment of the paragraph around it.</param>
    /// <returns>The region's laid-out element and the line it stands on.</returns>
    private static (LayoutElement Block, LayoutLine Line) LayOutBlock(
        BlockAlignment alignment, TextAlignment paragraphAlignment = TextAlignment.Left)
    {
        DrawElement[] elements = [Region(DrawElement.ElementType.ExtensionBlock, alignment, InlineVerticalAlignment.Top)];

        using var engine = new TypographyEngine(new TypographySettings
        {
            MaxWidth = 200f,
            MaxHeight = 200f,
            LanguageTag = "zh-Hans",
            FirstLineIndent = 0,
            Alignment = paragraphAlignment,
        });

        List<LayoutLine> lines = engine.PrepareAndLayout(elements, out _);
        List<LayoutElement> laidOut = engine.GetLayoutElements(elements);

        return (laidOut[0], lines[0]);
    }

    /// <summary>
    /// Lay out one line of text carrying an inline region with the given vertical alignment, and report where the
    /// region's box sits relative to the baseline (its top edge for Top, its centre for Middle, its bottom edge for
    /// Baseline and Bottom).
    /// </summary>
    /// <param name="alignment">Vertical alignment the region asks for.</param>
    /// <param name="height">Height of the region's box.</param>
    /// <returns>The measured distance from the baseline, and the line.</returns>
    private static (float BaselineRelative, LayoutLine Line) LayOutInline(
        InlineVerticalAlignment alignment, float height)
    {
        DrawElement[] elements =
        [
            Text("字"),
            Region(DrawElement.ElementType.ExtensionInline, BlockAlignment.Left, alignment, height),
        ];

        using var engine = new TypographyEngine(new TypographySettings
        {
            MaxWidth = 200f,
            MaxHeight = 200f,
            LanguageTag = "zh-Hans",
            FirstLineIndent = 0,
            Alignment = TextAlignment.Left,
        });

        List<LayoutLine> lines = engine.PrepareAndLayout(elements, out _);
        LayoutElement region = default;
        float baseline = 0f;

        foreach (LayoutElement element in engine.GetLayoutElements(elements))
        {
            if (element.SourceIndex == 0)
                baseline = element.BaselineY;
            else
                region = element;
        }

        float top = region.Position.Y - baseline;

        return (alignment switch
        {
            InlineVerticalAlignment.Top => top,
            InlineVerticalAlignment.Middle => top + (region.Size.Y * 0.5f),
            _ => top + region.Size.Y,
        }, lines[0]);
    }

    /// <summary>Baseline of a text element in a one-line layout, for the Top case's expectation.</summary>
    /// <returns>The line's ascent, in pixels.</returns>
    private static float TopCaseAscent()
    {
        (float top, LayoutLine line) = LayOutInline(InlineVerticalAlignment.Top, 24f);
        float ascent = line.Elements[0].BaselineY - line.Y;

        AssertThat(top <= ascent + 0.01f).OverrideFailureMessage(
            "the Top-aligned region sits below the line's top").IsTrue();

        return ascent;
    }

    /// <summary>Descent of the line, for the Bottom case's expectation.</summary>
    /// <returns>The line's descent, in pixels.</returns>
    private static float BottomCaseDescent()
    {
        (_, LayoutLine line) = LayOutInline(InlineVerticalAlignment.Bottom, 24f);

        return (line.Y + line.Height) - line.Elements[0].BaselineY;
    }

    /// <summary>One self-drawn region of the given kind.</summary>
    /// <param name="type">Which kind of region.</param>
    /// <param name="blockAlignment">Where a block region goes along its line.</param>
    /// <param name="vertical">Where an inline region sits across the line.</param>
    /// <param name="height">Height of its box.</param>
    /// <returns>The element.</returns>
    private static DrawElement Region(
        DrawElement.ElementType type,
        BlockAlignment blockAlignment,
        InlineVerticalAlignment vertical,
        float height = 20f) => new()
    {
        Type = type,
        Size = new Vector2(40f, height),
        Font = ThemeDB.FallbackFont,
        FontSize = (int)FontSize,
        Color = new Color(0.1f, 0.1f, 0.1f),
        BlockAlignment = blockAlignment,
        VerticalAlignment = vertical,
    };

    /// <summary>One character of text, so the line has a baseline to measure against.</summary>
    /// <param name="text">The text.</param>
    /// <returns>The element.</returns>
    private static DrawElement Text(string text) => new()
    {
        Type = DrawElement.ElementType.Text,
        Text = text,
        Font = ThemeDB.FallbackFont,
        FontSize = (int)FontSize,
        Color = new Color(0.1f, 0.1f, 0.1f),
    };
}
