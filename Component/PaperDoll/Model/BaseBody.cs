using System;
using System.Collections.Generic;

namespace GodotNodeExtension.Component.PaperDoll.Model;

/// <summary>
/// A whole doll asset: the skeleton plus every slot it exposes and the art that can fill those slots.
/// </summary>
/// <remarks>
/// The base body is a complete outfit in itself, not a scaffold that garments decorate. Every body
/// slot always resolves to exactly one variant, so the very first frame renders without any garment
/// being referenced, and a garment only ever <i>replaces</i> or <i>covers</i> geometry that already
/// exists. This is what lets different bodies ("male base", "chibi base") be swapped as data while
/// the garments that name their slots keep working provided the slot names match.
/// </remarks>
public sealed class BaseBody
{
    private readonly Dictionary<string, Slot> _slots = new(StringComparer.Ordinal);
    private readonly Dictionary<string, List<Renderable>> _variantsBySlot = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Renderable> _renderablesById = new(StringComparer.Ordinal);

    /// <summary>The display name of the asset, used in validation messages.</summary>
    public string Name { get; init; } = "BaseBody";

    /// <summary>The width of the design space in units.</summary>
    public float DesignWidth { get; init; } = 1000f;

    /// <summary>The height of the design space in units.</summary>
    public float DesignHeight { get; init; } = 1400f;

    /// <summary>The skeleton every slot's geometry is bound to.</summary>
    public required Skeleton Skeleton { get; init; }

    /// <summary>The body-shape sliders available for this asset.</summary>
    public required BodyParamSet BodyParams { get; init; }

    /// <summary>Every declared slot, body and garment.</summary>
    public IReadOnlyCollection<Slot> Slots => _slots.Values;

    /// <summary>Every renderable in the asset, keyed by identifier.</summary>
    public IReadOnlyCollection<Renderable> Renderables => _renderablesById.Values;

    /// <summary>Declares a slot. A later declaration with the same name replaces the earlier one.</summary>
    /// <param name="slot">The slot to declare.</param>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="slot"/> is null.</exception>
    public void AddSlot(Slot slot)
    {
        ArgumentNullException.ThrowIfNull(slot);
        _slots[slot.Name] = slot;
    }

    /// <summary>Adds a renderable as a variant of a slot.</summary>
    /// <param name="renderable">The renderable to add.</param>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="renderable"/> is null.</exception>
    public void AddRenderable(Renderable renderable)
    {
        ArgumentNullException.ThrowIfNull(renderable);
        _renderablesById[renderable.Id] = renderable;
        if (!_variantsBySlot.TryGetValue(renderable.SlotName, out var list))
        {
            list = [];
            _variantsBySlot[renderable.SlotName] = list;
        }

        list.Add(renderable);
    }

    /// <summary>Looks up a slot by name.</summary>
    /// <param name="name">The slot name.</param>
    /// <returns>The slot, or null when it does not exist.</returns>
    public Slot? FindSlot(string name) => _slots.TryGetValue(name, out var slot) ? slot : null;

    /// <summary>Looks up a renderable by identifier.</summary>
    /// <param name="id">The renderable identifier.</param>
    /// <returns>The renderable, or null when it does not exist.</returns>
    public Renderable? FindRenderable(string id) => _renderablesById.TryGetValue(id, out var r) ? r : null;

    /// <summary>Lists the variants declared for a slot.</summary>
    /// <param name="slotName">The slot name.</param>
    /// <returns>The variants, or an empty list when the slot has none.</returns>
    public IReadOnlyList<Renderable> VariantsOf(string slotName)
        => _variantsBySlot.TryGetValue(slotName, out var list) ? list : [];

    /// <summary>
    /// The variant used when a body slot has no explicit selection. The first declared variant wins,
    /// so declaration order is meaningful and a body slot is never empty.
    /// </summary>
    /// <param name="slotName">The slot name.</param>
    /// <returns>The default variant, or null when the slot declares none.</returns>
    public Renderable? DefaultVariantOf(string slotName)
    {
        var variants = VariantsOf(slotName);
        return variants.Count > 0 ? variants[0] : null;
    }
}
