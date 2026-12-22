namespace GodotNodeExtension.Tests.Typography;

using System.Collections.Generic;
using GdUnit4;
using Godot;
using GodotNodeExtension.Component.Typography.Core;
using GodotNodeExtension.Component.Typography.Core.Model;
using static GdUnit4.Assertions;

/// <summary>Paragraph spacing is a separate vertical interval, not extra line spacing.</summary>
[TestSuite]
[RequireGodotRuntime]
public class TypographyParagraphSpacingTest
{
    [TestCase]
    public void ParagraphSpacingSeparatesParagraphs()
    {
        var settings = new TypographySettings
        {
            LanguageTag = "zh-Hans",
            MaxWidth = 300f,
            ParagraphSpacing = 24f,
            LineSpacing = 0f,
        };

        var first = new DrawElement
        {
            Type = DrawElement.ElementType.Text,
            Text = "第一段。",
            Font = ThemeDB.FallbackFont,
            FontSize = 16,
            Color = new Color(0.1f, 0.1f, 0.1f),
        };
        var second = new DrawElement
        {
            Type = DrawElement.ElementType.Text,
            Text = "第二段。",
            Font = ThemeDB.FallbackFont,
            FontSize = 16,
            Color = new Color(0.1f, 0.1f, 0.1f),
        };
        var paragraphBreak = new DrawElement
        {
            Type = DrawElement.ElementType.Text,
            IsParagraphBreak = true,
        };

        using var engine = new TypographyEngine(settings);
        List<LayoutLine> lines = engine.PrepareAndLayout([first, paragraphBreak, second], out _);

        int secondParagraphStart = -1;
        for (int i = 0; i < lines.Count; i++)
        {
            if (lines[i].ParagraphIndex == 1)
            {
                secondParagraphStart = i;
                break;
            }
        }

        AssertThat(secondParagraphStart).IsGreater(0);

        LayoutLine before = lines[secondParagraphStart - 1];
        LayoutLine after = lines[secondParagraphStart];
        float gap = after.Y - (before.Y + before.Height);
        AssertThat(gap).IsGreaterEqual(24f);
    }
}
