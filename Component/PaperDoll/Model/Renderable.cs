using System;
using System.Collections.Generic;

namespace GodotNodeExtension.Component.PaperDoll.Model;

/// <summary>
/// A concrete piece of art that can fill a slot: a body-part variant or a garment.
/// </summary>
/// <remarks>
/// Both cases carry the same payload because the renderer treats them identically. The distinction
/// between "this is a body part" and "this is clothing" lives in <see cref="Slot.Kind"/>, not in the
/// geometry, which is what lets a garment replace a body region outright.
/// </remarks>
public sealed class Renderable
{
    /// <summary>The stable identifier stored in save data. Never a frame index or array position.</summary>
    public required string Id { get; init; }

    /// <summary>The slot this renderable fills.</summary>
    public required string SlotName { get; init; }

    /// <summary>The rest-pose geometry and its skin binding.</summary>
    public required SkinnedMesh Mesh { get; init; }

    /// <summary>
    /// Per-subpath colour slot names, in the order the subpaths appear in the mesh. A garment's
    /// palette and a body part's palette share this mechanism.
    /// </summary>
    public IReadOnlyList<string> ColorSlotNames { get; init; } = [];

    /// <summary>Optional tag for data-driven rules; see <see cref="Slot.HasTag"/>.</summary>
    public IReadOnlyCollection<string> Tags { get; init; } = [];

    /// <summary>
    /// Whether the renderer strokes this renderable's silhouette when outlines are enabled globally.
    /// Colour-only shading or line accents can opt out while the surrounding body keeps its contour.
    /// </summary>
    public bool StrokeEnabled { get; init; } = true;

    /// <summary>Fill and stroke opacity for this renderable, from zero to one.</summary>
    public double Opacity { get; init; } = 1.0;

    /// <summary>Reports whether the renderable carries a tag.</summary>
    /// <param name="tag">The tag to test.</param>
    /// <returns>True when present.</returns>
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
    public override string ToString() => $"Renderable({Id} @ {SlotName})";
}

/// <summary>
/// One entry of the resolved render list: what to draw, in what order, and how transparently.
/// </summary>
/// <param name="Renderable">The geometry to draw.</param>
/// <param name="DrawOrder">Resolved draw order; lower draws first (further back).</param>
/// <param name="Kind">Whether the entry came from the body or from a worn item.</param>
/// <param name="Covered">
/// True when the entry is laid out but must not be drawn, because a garment covers it. Seam solving
/// still needs it, which is why it is reported rather than dropped.
/// </param>
/// <param name="Alpha">
/// Multiplier applied to every subpath of the entry. A non-drawn cover entry keeps its alpha so a
/// caller that opts to render covered geometry gets the intended look.
/// </param>
public readonly record struct RenderEntry(
    Renderable Renderable,
    int DrawOrder,
    SlotKind Kind,
    bool Covered,
    float Alpha);

/// <summary>
/// The result of resolving a character state: the ordered list of entries to draw, plus everything
/// the caller needs to explain or validate that list.
/// </summary>
public sealed class OutfitResolution
{
    /// <summary>The resolved entries, ordered back to front.</summary>
    public required IReadOnlyList<RenderEntry> Entries { get; init; }

    /// <summary>Slots removed entirely by a garment's hide declaration.</summary>
    public required IReadOnlyCollection<string> HiddenSlots { get; init; }

    /// <summary>Slots kept for layout but marked as covered.</summary>
    public required IReadOnlyCollection<string> CoveredSlots { get; init; }

    /// <summary>Garment slots with nothing equipped.</summary>
    public required IReadOnlyCollection<string> EmptyGarmentSlots { get; init; }

    /// <summary>Finds the entry for a renderable identifier.</summary>
    /// <param name="renderableId">The identifier to look up.</param>
    /// <returns>The matching entry, or null when it is not in the resolved list.</returns>
    public RenderEntry? Find(string renderableId)
    {
        foreach (var entry in Entries)
        {
            if (string.Equals(entry.Renderable.Id, renderableId, StringComparison.Ordinal))
            {
                return entry;
            }
        }

        return null;
    }

    /// <summary>Reports whether a slot survived into the resolved list.</summary>
    /// <param name="slotName">The slot name to test.</param>
    /// <returns>True when at least one entry belongs to the slot.</returns>
    public bool ContainsSlot(string slotName)
    {
        foreach (var entry in Entries)
        {
            if (string.Equals(entry.Renderable.SlotName, slotName, StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }
}
