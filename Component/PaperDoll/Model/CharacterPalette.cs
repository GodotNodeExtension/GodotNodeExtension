using System;
using System.Collections.Generic;
using System.Globalization;

namespace GodotNodeExtension.Component.PaperDoll.Model;

/// <summary>
/// Colour slot name to packed 0xRRGGBB, shared by every part that references the slot.
/// </summary>
/// <remarks>
/// <para>
/// Kept separate from <see cref="CharacterState"/> on purpose. A doll application keeps one palette
/// and many saved states, and a palette copied into each state would make "the shirt should match the
/// hair" a per-save edit instead of a single change. It also lets a garment and a body part name the
/// same slot and be guaranteed the same colour, which is how a coordinated outfit stays coordinated.
/// </para>
/// <para>
/// Lookups are name-based like every other cross-reference in the component, so a colour can be
/// authored before the part that uses it exists.
/// </para>
/// </remarks>
public sealed class CharacterPalette
{
    private readonly Dictionary<string, int> _colors = new(StringComparer.Ordinal);

    /// <summary>Gets a colour, or the fallback when the slot is unset.</summary>
    /// <param name="colorSlot">The colour slot name.</param>
    /// <param name="fallback">Returned when the slot has no colour.</param>
    /// <returns>The packed 0xRRGGBB colour.</returns>
    public int Get(string colorSlot, int fallback = 0xFFFFFF)
        => _colors.TryGetValue(colorSlot, out var value) ? value : fallback;

    /// <summary>Sets a colour, clamping each channel into range.</summary>
    /// <param name="colorSlot">The colour slot name.</param>
    /// <param name="packedRgb">The packed 0xRRGGBB colour.</param>
    public void Set(string colorSlot, int packedRgb) => _colors[colorSlot] = packedRgb & 0xFFFFFF;

    /// <summary>Reports whether a slot has a colour.</summary>
    /// <param name="colorSlot">The colour slot name.</param>
    /// <returns>True when the slot is set.</returns>
    public bool Has(string colorSlot) => _colors.ContainsKey(colorSlot);

    /// <summary>Every colour slot currently set, in ordinal name order.</summary>
    /// <returns>The slot names.</returns>
    public IReadOnlyList<string> Slots()
    {
        var names = new List<string>(_colors.Keys);
        names.Sort(StringComparer.Ordinal);
        return names;
    }

    /// <summary>Removes every colour.</summary>
    public void Clear() => _colors.Clear();

    /// <summary>
    /// A read-only view suitable for the renderer, which takes colours as a dictionary.
    /// </summary>
    public IReadOnlyDictionary<string, int> AsReadOnly() => _colors;

    /// <summary>Builds a palette from the skin and hair colours a doll needs to look clothed at all.</summary>
    /// <param name="skin">Packed 0xRRGGBB skin colour.</param>
    /// <param name="hair">Packed 0xRRGGBB hair colour.</param>
    /// <returns>A palette with the standard slots filled in.</returns>
    public static CharacterPalette CreateDefault(int skin = 0xF2D7BD, int hair = 0x6B4A2F)
    {
        var palette = new CharacterPalette();
        palette.Set("skin", skin);
        palette.Set("hair", hair);
        palette.Set("main", 0xD8DEE8);
        palette.Set("trim", 0x2C4A72);
        palette.Set("line", 0x3A2E28);
        return palette;
    }

    /// <summary>
    /// Reads a colour from asset text, accepting <c>#rrggbb</c>, <c>#aarrggbb</c> or a packed integer.
    /// </summary>
    /// <remarks>
    /// Both forms are accepted because both are natural: an author writing a palette by hand thinks in
    /// hex, while a generator that already has the number writes the number. A palette that silently
    /// dropped an unparsable colour would draw those regions in the fallback grey, which is the kind of
    /// wrong that looks deliberate.
    /// </remarks>
    /// <param name="text">The text to read.</param>
    /// <param name="packedRgb">Receives the packed 0xRRGGBB value.</param>
    /// <returns>True when the text was understood.</returns>
    public static bool TryParsePackedRgb(string? text, out int packedRgb)
    {
        packedRgb = 0;
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        var trimmed = text.Trim();
        if (trimmed.StartsWith('#'))
        {
            var digits = trimmed[1..];
            if (digits.Length == 8)
            {
                // #aarrggbb: the asset layer stores no alpha, so the alpha byte is read and dropped
                // rather than shifting the colour channels into the wrong place.
                digits = digits[2..];
            }

            if (digits.Length != 6 || !int.TryParse(digits, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var hex))
            {
                return false;
            }

            packedRgb = hex & 0xFFFFFF;
            return true;
        }

        if (!int.TryParse(trimmed, NumberStyles.Integer, CultureInfo.InvariantCulture, out var number))
        {
            return false;
        }

        packedRgb = number & 0xFFFFFF;
        return true;
    }
}
