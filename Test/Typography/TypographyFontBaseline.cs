namespace GodotNodeExtension.Tests.Typography;

using System;
using Godot;
using GodotNodeExtension.Component.GodotSkia;
using SkiaSharp;

/// <summary>
/// Guards the Typography layout cases whose exact numbers depend on the font the Skia conversion resolves.
/// <para>
/// Godot's embedded default theme font is WOFF2, which SkiaSharp cannot decode. The conversion therefore
/// falls back to the first system font covering CJK. On Windows that is Microsoft YaHei UI, whose metrics the
/// existing golden baselines were recorded with; a Linux runner without a CJK fallback gets DejaVu Sans and
/// missing glyphs instead. Those two environments cannot produce the same numbers, so cases that compare
/// against the Windows baselines skip rather than fail when the fallback is not available.
/// </para>
/// </summary>
internal static class TypographyFontBaseline
{
    private const string ExpectedFamily = "Microsoft YaHei UI";

    /// <summary>
    /// Whether the fallback font the layout will measure with is the one the baselines were recorded with.
    /// </summary>
    /// <param name="caseName">Case name to put in the skip notice.</param>
    /// <returns>True when the font-dependent assertions can run.</returns>
    public static bool HasBaselineFont(string caseName)
    {
        // Do not dispose the typeface: it is the cached, process-wide instance other tests and producers use.
        SKTypeface? typeface = ThemeDB.FallbackFont?.ToSkTypeface();
        if (string.Equals(typeface?.FamilyName, ExpectedFamily, StringComparison.Ordinal))
            return true;

        GD.Print($"[skip] {caseName}: no system font covers CJK here");
        return false;
    }
}
