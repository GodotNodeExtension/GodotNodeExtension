using System;
using System.Collections.Generic;

namespace GodotNodeExtension.Component.PaperDoll.Model;

/// <summary>
/// Whether a render slot comes from the base body or from a garment.
/// </summary>
public enum SlotKind
{
    /// <summary>A region of the base body. Exactly one variant per body slot is always active.</summary>
    Body,

    /// <summary>A worn item. Zero or one item per garment slot is active, depending on equipping.</summary>
    Garment,
}

/// <summary>
/// How many renderables a slot contributes at once.
/// </summary>
/// <remarks>
/// This distinction is not cosmetic. Treating a garment as a single drawable with swappable variants
/// works for a hairstyle and fails for a pair of bracelets: both halves have to be on screen at the
/// same time. The mirror expander is what makes the difference unavoidable, because it produces a
/// second geometry for the same region, not an alternative to the first.
/// </remarks>
public enum SlotMode
{
    /// <summary>
    /// Exactly one renderable is drawn, chosen from the slot's variants. Use for a region where the
    /// variants are alternatives: a hairstyle, a face shape, a skirt length.
    /// </summary>
    Exclusive,

    /// <summary>
    /// Every registered renderable is drawn, subject to its own visibility. Use for regions that
    /// occur more than once: the left and right halves of a symmetric limb, stacked accessories.
    /// </summary>
    Multi,
}

/// <summary>
/// Where a render slot sits in the draw order, expressed relative to another slot rather than as an
/// absolute number.
/// </summary>
/// <remarks>
/// Anchor-relative ordering is what makes an asset portable. An absolute z-index baked into a
/// garment only means something next to the exact body it was authored against, and it silently
/// produces wrong layering when a different sleeve or hem is equipped. Anchoring to "before the
/// chest" or "after the hips" keeps the intent and survives slot changes.
/// </remarks>
public sealed class LayerAnchor
{
    /// <summary>The name of the slot this one is ordered relative to.</summary>
    public required string AnchorSlot { get; init; }

    /// <summary>True to draw before (behind) the anchor, false to draw after (in front of) it.</summary>
    public required bool Before { get; init; }

    /// <summary>
    /// Tie-break for several slots sharing one anchor and side. Lower values draw first. Slots with
    /// equal keys fall back to ordinal name order so the result never depends on insertion order.
    /// </summary>
    public int Tiebreak { get; init; }

    /// <summary>
    /// Creates an anchor that draws behind <paramref name="slotName"/>.
    /// </summary>
    /// <param name="slotName">The slot to draw before.</param>
    /// <param name="tiebreak">Tie-break value among slots sharing this anchor and side.</param>
    /// <returns>The anchor.</returns>
    public static LayerAnchor Behind(string slotName, int tiebreak = 0)
        => new() { AnchorSlot = slotName, Before = true, Tiebreak = tiebreak };

    /// <summary>Creates an anchor that draws in front of <paramref name="slotName"/>.</summary>
    /// <param name="slotName">The slot to draw after.</param>
    /// <param name="tiebreak">Tie-break value among slots sharing this anchor and side.</param>
    /// <returns>The anchor.</returns>
    public static LayerAnchor InFrontOf(string slotName, int tiebreak = 0)
        => new() { AnchorSlot = slotName, Before = false, Tiebreak = tiebreak };

    /// <inheritdoc/>
    public override string ToString()
        => $"{(Before ? "behind" : "in front of")} {AnchorSlot} (tie {Tiebreak})";
}

/// <summary>
/// A named region of the character that can be rendered, replaced or hidden by a garment.
/// </summary>
/// <remarks>
/// <para>
/// "Body part" and "slot" are two faces of one thing: the part is the anatomy it represents, the
/// slot is its replaceability. Modelling them as a single concept means swapping a body part and
/// wearing a garment use the same mechanism, so there is no second code path to keep in sync.
/// </para>
/// <para>
/// Not sealed because <see cref="BodySlot"/> and <see cref="GarmentSlot"/> are the two concrete
/// kinds; those two are sealed. The resolver must not assume which one it holds — for example
/// <c>HideSlots</c> lives on the garment kind only, and a body slot has no equivalent.
/// </para>
/// </remarks>
public abstract class Slot
{
    /// <summary>The slot's unique name, referenced by garment cover and hide declarations.</summary>
    public required string Name { get; init; }

    /// <summary>Whether the slot is body geometry or a worn item.</summary>
    public required SlotKind Kind { get; init; }

    /// <summary>Whether the slot draws one renderable or all of them.</summary>
    public SlotMode Mode { get; init; } = SlotMode.Exclusive;

    /// <summary>
    /// The base draw order. Body slots use it directly; garment slots resolve it from
    /// <see cref="Anchor"/> when an anchor is set.
    /// </summary>
    public int DrawOrder { get; init; }

    /// <summary>Anchor-relative ordering, or null to use <see cref="DrawOrder"/> directly.</summary>
    public LayerAnchor? Anchor { get; init; }

    /// <summary>
    /// Free-form labels used by rule matching, such as <c>upper</c>, <c>tight</c> or <c>shoes</c>.
    /// Matching is exact and case-sensitive.
    /// </summary>
    public IReadOnlyCollection<string> Tags { get; init; } = [];

    /// <summary>
    /// The bones this slot's geometry is allowed to be influenced by. For a garment this is the
    /// candidate set that stops a hem from being dragged by an unrelated limb.
    /// </summary>
    public IReadOnlyCollection<string> CoversBones { get; init; } = [];

    /// <summary>Looks up the draw order, resolving the anchor through <paramref name="resolve"/>.</summary>
    /// <param name="resolve">Maps a slot name to its resolved order, or null when unknown.</param>
    /// <returns>The resolved draw order.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="resolve"/> is null.</exception>
    public int ResolveDrawOrder(Func<string, int?> resolve)
    {
        ArgumentNullException.ThrowIfNull(resolve);
        if (Anchor is null)
        {
            return DrawOrder;
        }

        var anchorOrder = resolve(Anchor.AnchorSlot);
        if (anchorOrder is null)
        {
            // A dangling anchor is reported by the resolver's validation; fall back to the declared
            // order so rendering still produces something deterministic.
            return DrawOrder;
        }

        return Anchor.Before ? anchorOrder.Value - 1 : anchorOrder.Value + 1;
    }

    /// <summary>Reports whether the slot carries a tag.</summary>
    /// <param name="tag">The tag to test.</param>
    /// <returns>True when the tag is present.</returns>
    public bool HasTag(string tag)
    {
        foreach (var candidate in Tags)
        {
            if (string.Equals(candidate, tag, StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }

    /// <inheritdoc/>
    public override string ToString() => $"Slot({Name}, {Kind}, order={DrawOrder})";
}

/// <summary>A base-body region: a slot that always renders exactly one of its variants.</summary>
public sealed class BodySlot : Slot
{
    /// <summary>Creates a body slot from its name and draw order.</summary>
    /// <param name="name">The slot name.</param>
    /// <param name="drawOrder">The base draw order.</param>
    /// <param name="mode">Whether the slot draws one variant or all of them.</param>
    /// <returns>The body slot.</returns>
    public static BodySlot Create(string name, int drawOrder, SlotMode mode = SlotMode.Exclusive) => new()
    {
        Name = name,
        Kind = SlotKind.Body,
        Mode = mode,
        DrawOrder = drawOrder,
    };
}

/// <summary>A worn item: a slot that renders only while something is equipped in it.</summary>
public sealed class GarmentSlot : Slot
{
    /// <summary>
    /// The group that limits the slot to one item at a time. Two items sharing an exclusive group
    /// cannot be worn together, which is what keeps the resolved draw order deterministic instead of
    /// leaving "who covers whom" to sort order. Meaningful only for <see cref="SlotMode.Exclusive"/>.
    /// </summary>
    public string? ExclusiveGroup { get; init; }

    /// <summary>Slot names hidden while an item is equipped here, whether body or garment slots.</summary>
    public IReadOnlyCollection<string> HideSlots { get; init; } = [];

    /// <summary>Slot names covered while an item is equipped here: laid out but not drawn.</summary>
    public IReadOnlyCollection<string> CoverSlots { get; init; } = [];

    /// <summary>Creates a garment slot from its name and layer anchor.</summary>
    /// <param name="name">The slot name.</param>
    /// <param name="anchor">The layer anchor that positions it in the draw order.</param>
    /// <param name="exclusiveGroup">The one-at-a-time group, or null for a non-exclusive slot.</param>
    /// <param name="mode">Whether the slot draws one item or all equipped items.</param>
    /// <returns>The garment slot.</returns>
    public static GarmentSlot Create(
        string name,
        LayerAnchor anchor,
        string? exclusiveGroup = null,
        SlotMode mode = SlotMode.Exclusive) => new()
    {
        Name = name,
        Kind = SlotKind.Garment,
        Mode = mode,
        Anchor = anchor,
        ExclusiveGroup = exclusiveGroup,
    };
}
