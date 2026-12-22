namespace GodotNodeExtension.Tests.Typography;

using System;
using GdUnit4;
using Godot;
using GodotNodeExtension.Component.Typography.Core;
using GodotNodeExtension.Component.Typography.Core.Model;
using static GdUnit4.Assertions;

/// <summary>
/// Streaming must be the same layout as a full pass, not merely a cheaper one. The unfrozen tail is
/// prepared as a sub-document, so every piece of compile-phase metadata the line breaker consults has to
/// travel with it; losing the ruby groups is exactly the case that splits an annotation from its base.
/// </summary>
[TestSuite]
[RequireGodotRuntime]
public class TypographyStreamingMetadataTest
{
    /// <summary>
    /// A group annotation over two characters is atomic. With a one-character measure the full layout
    /// keeps 東京 together; a streamed tail that forgot the ruby group would be free to break between the
    /// two clusters.
    /// </summary>
    [TestCase]
    public void AStreamedRubyGroupBreaksWhereTheFullLayoutDoes()
    {
        DrawElement[] elements = [Annotated(), Tail()];

        int fullLines;
        using (var full = new TypographyEngine(Settings()))
        {
            full.PrepareAndLayout(elements.AsSpan(), out _);
            fullLines = full.Lines.Count;
        }

        int streamLines;
        using (var stream = new TypographyEngine(Settings()))
        {
            stream.Append(elements[0], 0);
            stream.Append(elements[1], 1);
            stream.Flush();
            streamLines = stream.Lines.Count;
        }

        AssertThat(streamLines).OverrideFailureMessage(
            $"the streamed tail produced {streamLines} line(s) while the full layout produced {fullLines}; " +
            "the ruby group or its language metadata was lost when the tail was rebuilt")
            .IsEqual(fullLines);
    }

    private static TypographySettings Settings() => new()
    {
        MaxWidth = 20f,
        LanguageTag = "ja",
        LineSpacing = 0f,
        ParagraphSpacing = 0f,
    };

    private static DrawElement Annotated() => new()
    {
        Type = DrawElement.ElementType.Text,
        Text = "東京",
        RubyText = "とうきょう",
        LanguageTag = "ja",
        Font = ThemeDB.FallbackFont,
        FontSize = 16,
        Color = new Color(0.1f, 0.1f, 0.1f),
    };

    private static DrawElement Tail() => new()
    {
        Type = DrawElement.ElementType.Text,
        Text = "です",
        LanguageTag = "ja",
        Font = ThemeDB.FallbackFont,
        FontSize = 16,
        Color = new Color(0.1f, 0.1f, 0.1f),
    };
}
