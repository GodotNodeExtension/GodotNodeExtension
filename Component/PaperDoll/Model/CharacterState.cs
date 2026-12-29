using System;
using System.Collections.Generic;
using System.Globalization;

namespace GodotNodeExtension.Component.PaperDoll.Model;

/// <summary>
/// The worn items and body-part choices of one character: the state that is saved and loaded.
/// </summary>
/// <remarks>
/// Every selection is stored by stable identifier, never by frame index or array position. Selecting
/// by position is what makes a saved character break silently as soon as an asset is re-exported with
/// one extra variant in the middle of the list.
/// </remarks>
public sealed class CharacterState
{
    private readonly Dictionary<string, string> _bodySelections = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string?> _garmentSelections = new(StringComparer.Ordinal);

    /// <summary>The body slider values for this character.</summary>
    public required BodyParamSet BodyParams { get; init; }

    /// <summary>
    /// The colour palette. Keys are colour slot names, values are packed 0xRRGGBB. A garment and the
    /// body reference the same palette, which is what makes "shirt matches the hair" a one-entry
    /// change rather than a copy.
    /// </summary>
    public Dictionary<string, int> Palette { get; } = new(StringComparer.Ordinal);

    /// <summary>Chooses a body-part variant for a body slot.</summary>
    /// <param name="slotName">The body slot name.</param>
    /// <param name="renderableId">The variant identifier.</param>
    public void SelectBodyVariant(string slotName, string renderableId)
        => _bodySelections[slotName] = renderableId;

    /// <summary>Gets the chosen variant identifier for a body slot.</summary>
    /// <param name="slotName">The body slot name.</param>
    /// <returns>The identifier, or null when the default variant should be used.</returns>
    public string? GetBodyVariant(string slotName)
        => _bodySelections.TryGetValue(slotName, out var id) ? id : null;

    /// <summary>Equips an item in a garment slot, replacing whatever was there.</summary>
    /// <param name="slotName">The garment slot name.</param>
    /// <param name="renderableId">The item identifier.</param>
    public void Equip(string slotName, string renderableId)
        => _garmentSelections[slotName] = renderableId;

    /// <summary>Removes whatever is equipped in a garment slot.</summary>
    /// <param name="slotName">The garment slot name.</param>
    /// <returns>True when something was equipped and has now been removed.</returns>
    public bool Unequip(string slotName) => _garmentSelections.Remove(slotName);

    /// <summary>Gets the item equipped in a garment slot.</summary>
    /// <param name="slotName">The garment slot name.</param>
    /// <returns>The item identifier, or null when the slot is empty.</returns>
    public string? GetEquipped(string slotName)
        => _garmentSelections.TryGetValue(slotName, out var id) ? id : null;

    /// <summary>Every garment slot that currently holds an item, in ordinal name order.</summary>
    /// <returns>The occupied slot names.</returns>
    public IReadOnlyList<string> OccupiedGarmentSlots()
    {
        var names = new List<string>();
        foreach (var (slot, id) in _garmentSelections)
        {
            if (id is not null)
            {
                names.Add(slot);
            }
        }

        names.Sort(StringComparer.Ordinal);
        return names;
    }

    /// <summary>Removes every body selection, garment selection and palette entry.</summary>
    public void Clear()
    {
        _bodySelections.Clear();
        _garmentSelections.Clear();
        Palette.Clear();
    }

    /// <summary>Looks up a palette colour.</summary>
    /// <param name="colorSlot">The colour slot name.</param>
    /// <param name="fallback">The value returned when the slot is unset.</param>
    /// <returns>The packed 0xRRGGBB colour.</returns>
    public int GetColor(string colorSlot, int fallback = 0xFFFFFF)
        => Palette.TryGetValue(colorSlot, out var value) ? value : fallback;

    /// <summary>Sets a palette colour.</summary>
    /// <param name="colorSlot">The colour slot name.</param>
    /// <param name="packedRgb">The packed 0xRRGGBB colour.</param>
    public void SetColor(string colorSlot, int packedRgb) => Palette[colorSlot] = packedRgb;

    /// <inheritdoc/>
    public override string ToString()
        => string.Create(
            CultureInfo.InvariantCulture,
            $"CharacterState(body={_bodySelections.Count}, garments={_garmentSelections.Count}, palette={Palette.Count})");
}
