using System;
using System.Text;

namespace GodotNodeExtension.Component.Typography.Core.Model;

/// <summary>
/// Formats page labels from a <see cref="PageNumberingStyle"/>. The caller supplies the logical number; the
/// formatter only applies the section's mode and format string.
/// </summary>
public static class PageNumberFormatter
{
    /// <summary>Format a page number, or return null when the section suppresses numbering.</summary>
    /// <param name="number">Logical page number within the section.</param>
    /// <param name="style">Section numbering policy.</param>
    /// <param name="total">Total counted pages, when the format uses <c>{total}</c>.</param>
    /// <returns>The formatted label, or null for <see cref="PageNumberMode.None"/>.</returns>
    public static string? Format(int number, PageNumberingStyle style, int? total = null)
    {
        ArgumentNullException.ThrowIfNull(style);

        if (style.Mode == PageNumberMode.None)
            return null;

        string label = style.Mode is PageNumberMode.LowerRoman or PageNumberMode.UpperRoman
            ? ToRoman(number, style.Mode == PageNumberMode.UpperRoman)
            : number.ToString(System.Globalization.CultureInfo.InvariantCulture);

        string text = style.Format.Replace("{n}", label, StringComparison.Ordinal);

        if (total is { } counted)
            text = text.Replace("{total}", counted.ToString(System.Globalization.CultureInfo.InvariantCulture),
                StringComparison.Ordinal);

        return text;
    }

    /// <summary>Convert a positive integer to Roman numerals.</summary>
    /// <param name="number">Positive integer.</param>
    /// <param name="upper">True for upper-case numerals.</param>
    /// <returns>The Roman numeral.</returns>
    public static string ToRoman(int number, bool upper = false)
    {
        if (number <= 0)
            return number.ToString(System.Globalization.CultureInfo.InvariantCulture);

        (int Value, string Text)[] values =
        [
            (1000, "M"), (900, "CM"), (500, "D"), (400, "CD"),
            (100, "C"), (90, "XC"), (50, "L"), (40, "XL"),
            (10, "X"), (9, "IX"), (5, "V"), (4, "IV"), (1, "I"),
        ];

        var builder = new StringBuilder();
        foreach ((int value, string text) in values)
        {
            while (number >= value)
            {
                builder.Append(text);
                number -= value;
            }
        }

        string result = builder.ToString();
        return upper ? result : result.ToLowerInvariant();
    }
}
