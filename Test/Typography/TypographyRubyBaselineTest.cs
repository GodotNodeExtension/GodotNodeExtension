namespace GodotNodeExtension.Tests.Typography;

using System;
using GdUnit4;
using Godot;
using GodotNodeExtension.Component.Typography.Core;
using GodotNodeExtension.Component.Typography.Core.Model;
using static GdUnit4.Assertions;

/// <summary>
/// Tone marks change a glyph's ink, not the annotation's baseline. Four pinyin syllables with different tones
/// therefore have to sit on one shared baseline, even though their ink boxes have different heights.
/// </summary>
[TestSuite]
[RequireGodotRuntime]
public class TypographyRubyBaselineTest
{
    [TestCase]
    public void DifferentToneMarksShareOneAnnotationBaseline()
    {
        DrawElement[] elements =
        [
            Annotated("汉", "hàn"),
            Annotated("语", "yǔ"),
            Annotated("拼", "pīn"),
            Annotated("音", "yīn"),
        ];

        using var engine = new TypographyEngine(new TypographySettings
        {
            LanguageTag = "zh-Hans",
            MaxWidth = 300f,
        });

        engine.PrepareAndLayout(elements, out _);

        float? baseline = null;
        int annotations = 0;

        foreach (LayoutElement element in engine.GetLayoutElements(elements))
        {
            if (element.Ruby is not { } ruby)
                continue;

            annotations++;

            if (baseline is null)
                baseline = ruby.BaselineY;
            else
                AssertThat(Math.Abs(ruby.BaselineY - baseline.Value)).OverrideFailureMessage(
                    $"'{ruby.Text}' sits at {ruby.BaselineY:F3}, not on the shared {baseline.Value:F3}")
                    .IsLess(0.01f);
        }

        AssertThat(annotations).IsEqual(4);
    }

    private static DrawElement Annotated(string text, string reading) => new()
    {
        Type = DrawElement.ElementType.Text,
        Text = text,
        Ruby = new RubySpec { Text = reading, Distribution = RubyDistribution.Mono },
        Font = ThemeDB.FallbackFont,
        FontSize = 16,
        Color = new Color(0.1f, 0.1f, 0.1f),
    };
}
