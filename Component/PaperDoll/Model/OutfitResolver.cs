using System;
using System.Collections.Generic;

namespace GodotNodeExtension.Component.PaperDoll.Model;

/// <summary>The wearable items available to a character.</summary>
public sealed class Wardrobe
{
    private readonly Dictionary<string, Renderable> _items = new(StringComparer.Ordinal);
    private readonly Dictionary<string, List<Renderable>> _itemsBySlot = new(StringComparer.Ordinal);

    /// <summary>Registers an item. A later registration with the same identifier replaces the earlier one.</summary>
    /// <param name="item">The item to register.</param>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="item"/> is null.</exception>
    public void Add(Renderable item)
    {
        ArgumentNullException.ThrowIfNull(item);
        _items[item.Id] = item;
        if (!_itemsBySlot.TryGetValue(item.SlotName, out var list))
        {
            list = [];
            _itemsBySlot[item.SlotName] = list;
        }

        list.Add(item);
    }

    /// <summary>Looks up an item by identifier.</summary>
    /// <param name="id">The item identifier.</param>
    /// <returns>The item, or null when it is not registered.</returns>
    public Renderable? Find(string id) => _items.TryGetValue(id, out var item) ? item : null;

    /// <summary>Lists the items registered for a garment slot.</summary>
    /// <param name="slotName">The garment slot name.</param>
    /// <returns>The items, or an empty list when none are registered.</returns>
    public IReadOnlyList<Renderable> ItemsFor(string slotName)
        => _itemsBySlot.TryGetValue(slotName, out var list) ? list : [];

    /// <summary>Every registered item.</summary>
    public IReadOnlyCollection<Renderable> All => _items.Values;

    /// <summary>
    /// Removes every item, for a caller that reloads assets into an existing wardrobe.
    /// </summary>
    /// <remarks>
    /// Present so a reload does not have to replace the wardrobe object. A caller holding the wardrobe
    /// as a field would otherwise have to make every reader go through an indirection that can change
    /// under it, which is the shape of bug where a stale list is drawn for one frame after a reload.
    /// </remarks>
    public void Clear()
    {
        _items.Clear();
        _itemsBySlot.Clear();
    }
}

/// <summary>
/// One slot's contribution to the resolved render list, before global ordering.
/// </summary>
/// <param name="Renderable">The geometry.</param>
/// <param name="Slot">The slot the geometry fills.</param>
/// <param name="DrawOrder">Resolved draw order.</param>
/// <param name="Alpha">Alpha multiplier for the entry.</param>
internal readonly record struct SlotContribution(
    Renderable Renderable,
    Slot Slot,
    int DrawOrder,
    float Alpha);

/// <summary>
/// Turns a character state into an ordered, deterministic list of things to draw.
/// </summary>
/// <remarks>
/// <para>
/// <b>Pure.</b> Nothing here mutates the body, the wardrobe or the state, and the same inputs always
/// produce the same sequence. That is deliberate: outfit assembly is where a doll system accumulates
/// "why is this hem in front of that skirt" bugs, and a pure function can be pinned down by unit
/// tests without a renderer, a scene or a frame loop.
/// </para>
/// <para>
/// <b>Order of operations.</b> Garments resolve first, then their rules are applied to everything
/// else, then the surviving entries are sorted. A garment may therefore hide another garment
/// regardless of declaration order, and the result does not depend on dictionary iteration order
/// anywhere: sorting falls back to ordinal slot and identifier comparison for ties.
/// </para>
/// <para>
/// <b>Hide versus cover.</b> Hiding removes geometry outright — a long skirt replaces the legs.
/// Covering keeps the geometry in the list but marks it not-drawn, because seam solving still needs
/// the shape underneath: a waistband has to know where the untucked shirt ended even though the
/// shirt is invisible.
/// </para>
/// </remarks>
public static class OutfitResolver
{
    /// <summary>Resolves a character state into a render list.</summary>
    /// <param name="body">The base body asset.</param>
    /// <param name="wardrobe">The available garments. May be empty.</param>
    /// <param name="state">The worn items and body-part selections.</param>
    /// <returns>The resolution, including hidden and covered slot bookkeeping.</returns>
    /// <exception cref="ArgumentNullException">Thrown when an argument is null.</exception>
    public static OutfitResolution Resolve(BaseBody body, Wardrobe wardrobe, CharacterState state)
    {
        ArgumentNullException.ThrowIfNull(body);
        ArgumentNullException.ThrowIfNull(wardrobe);
        ArgumentNullException.ThrowIfNull(state);

        var hidden = new HashSet<string>(StringComparer.Ordinal);
        var covered = new HashSet<string>(StringComparer.Ordinal);
        var contributions = new List<SlotContribution>(body.Slots.Count);
        var emptyGarmentSlots = new List<string>();
        var orders = ResolveAllOrders(body);

        // Pass 1: body slots contribute their geometry. An exclusive slot draws exactly one variant;
        // a multi slot draws every variant it declares, which is how a mirrored region keeps both
        // halves on screen at once.
        foreach (var slot in SortedSlots(body, SlotKind.Body))
        {
            var variants = ResolveBodyVariants(body, state, slot);
            foreach (var variant in variants)
            {
                contributions.Add(new SlotContribution(variant, slot, orders[slot.Name], 1f));
            }
        }

        // Pass 2: garment slots contribute only while occupied.
        foreach (var slot in SortedSlots(body, SlotKind.Garment))
        {
            var equippedId = state.GetEquipped(slot.Name);
            if (equippedId is null)
            {
                emptyGarmentSlots.Add(slot.Name);
                continue;
            }

            var item = wardrobe.Find(equippedId);
            if (item is null)
            {
                // An unknown identifier is reported by validation; skipping keeps resolution total so
                // the caller still renders the rest of the doll.
                emptyGarmentSlots.Add(slot.Name);
                continue;
            }

            contributions.Add(new SlotContribution(item, slot, orders[slot.Name], 1f));

            if (slot is not GarmentSlot garment)
            {
                continue;
            }

            // Pass 3: this garment's rules apply to every slot, body or garment, that resolves later.
            // A slot naming itself is a no-op rather than a directive to hide the garment the player
            // just equipped; validation warns about it so the author can clean it up.
            foreach (var name in garment.HideSlots)
            {
                if (!string.Equals(name, garment.Name, StringComparison.Ordinal))
                {
                    hidden.Add(name);
                }
            }

            foreach (var name in garment.CoverSlots)
            {
                if (!string.Equals(name, garment.Name, StringComparison.Ordinal))
                {
                    covered.Add(name);
                }
            }
        }

        var entries = new List<RenderEntry>(contributions.Count);
        foreach (var contribution in contributions)
        {
            var slotName = contribution.Slot.Name;
            if (hidden.Contains(slotName))
            {
                continue;
            }

            entries.Add(new RenderEntry(
                contribution.Renderable,
                contribution.DrawOrder,
                contribution.Slot.Kind,
                covered.Contains(slotName),
                contribution.Alpha));
        }

        // HiddenSlots and CoveredSlots report the declared rules verbatim, including a slot that ends
        // up with nothing in it. Filtering them down to the slots that actually had geometry would
        // hide the very case a caller most wants to see: a garment hiding a region that turned out to
        // be empty. Validation is what rejects a nonsensical rule such as a slot hiding itself.
        SortEntries(entries, body);

        return new OutfitResolution
        {
            Entries = entries,
            HiddenSlots = hidden,
            CoveredSlots = covered,
            EmptyGarmentSlots = emptyGarmentSlots,
        };
    }

    private static IReadOnlyList<Renderable> ResolveBodyVariants(BaseBody body, CharacterState state, Slot slot)
    {
        if (slot.Mode == SlotMode.Multi)
        {
            // Every variant of the slot is drawn. There is no selection to make: the variants are
            // separate pieces of one region, such as the two halves of a symmetric limb.
            return body.VariantsOf(slot.Name);
        }

        var selectedId = state.GetBodyVariant(slot.Name);
        if (selectedId is not null)
        {
            var selected = body.FindRenderable(selectedId);
            // Reject a selection that belongs to a different slot rather than silently drawing the
            // wrong geometry there.
            if (selected is not null && string.Equals(selected.SlotName, slot.Name, StringComparison.Ordinal))
            {
                return [selected];
            }
        }

        var fallback = body.DefaultVariantOf(slot.Name);
        return fallback is null ? [] : [fallback];
    }

    /// <summary>
    /// Resolves every slot's draw order once, following anchors iteratively so a cyclic chain cannot
    /// recurse forever. A slot whose anchor chain is broken or cyclic falls back to its declared
    /// <see cref="Slot.DrawOrder"/>, which keeps rendering deterministic; validation reports the cycle
    /// separately.
    /// </summary>
    private static Dictionary<string, int> ResolveAllOrders(BaseBody body)
    {
        var resolved = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var slot in body.Slots)
        {
            ResolveOne(slot);
        }

        return resolved;

        int ResolveOne(Slot slot)
        {
            if (resolved.TryGetValue(slot.Name, out var cached))
            {
                return cached;
            }

            var order = slot.DrawOrder;
            if (slot.Anchor is { } anchor)
            {
                var anchorSlot = body.FindSlot(anchor.AnchorSlot);
                if (anchorSlot is not null)
                {
                    // Park a sentinel before recursing so an anchor cycle terminates at the fallback
                    // instead of blowing the stack.
                    resolved[slot.Name] = order;
                    var anchorOrder = ResolveOne(anchorSlot);
                    order = slot.ResolveDrawOrder(_ => anchorOrder);
                }
            }

            resolved[slot.Name] = order;
            return order;
        }
    }

    private static List<Slot> SortedSlots(BaseBody body, SlotKind kind)
    {
        var slots = new List<Slot>();
        foreach (var slot in body.Slots)
        {
            if (slot.Kind == kind)
            {
                slots.Add(slot);
            }
        }

        slots.Sort(static (left, right) => string.CompareOrdinal(left.Name, right.Name));
        return slots;
    }

    /// <summary>
    /// Orders entries back to front. Ties on draw order are broken by the slot anchor's tie-break
    /// value, then by slot name, then by identifier, so the sequence is fully determined by the data.
    /// </summary>
    private static void SortEntries(List<RenderEntry> entries, BaseBody body)
    {
        entries.Sort((left, right) =>
        {
            var byOrder = left.DrawOrder.CompareTo(right.DrawOrder);
            if (byOrder != 0)
            {
                return byOrder;
            }

            var leftTiebreak = body.FindSlot(left.Renderable.SlotName)?.Anchor?.Tiebreak ?? 0;
            var rightTiebreak = body.FindSlot(right.Renderable.SlotName)?.Anchor?.Tiebreak ?? 0;
            var byTiebreak = leftTiebreak.CompareTo(rightTiebreak);
            if (byTiebreak != 0)
            {
                return byTiebreak;
            }

            var bySlot = string.CompareOrdinal(left.Renderable.SlotName, right.Renderable.SlotName);
            return bySlot != 0 ? bySlot : string.CompareOrdinal(left.Renderable.Id, right.Renderable.Id);
        });
    }

    /// <summary>
    /// Validates that every garment rule names something the body actually has, and that body slots
    /// are never empty.
    /// </summary>
    /// <param name="body">The base body asset.</param>
    /// <param name="wardrobe">The available garments.</param>
    /// <returns>The findings; empty when the asset pair is consistent.</returns>
    /// <exception cref="ArgumentNullException">Thrown when an argument is null.</exception>
    public static IReadOnlyList<AssetIssue> Validate(BaseBody body, Wardrobe wardrobe)
    {
        ArgumentNullException.ThrowIfNull(body);
        ArgumentNullException.ThrowIfNull(wardrobe);
        var issues = new List<AssetIssue>();
        var context = body.Name;

        var exclusiveGroups = new Dictionary<string, string>(StringComparer.Ordinal);

        foreach (var slot in body.Slots)
        {
            if (slot.Kind == SlotKind.Body && body.VariantsOf(slot.Name).Count == 0)
            {
                issues.Add(new AssetIssue(AssetIssueSeverity.Error, "empty-body-slot",
                    $"{context}: body slot '{slot.Name}' declares no variant, so the doll would render an empty region."));
            }

            if (slot.Anchor is { } anchor && body.FindSlot(anchor.AnchorSlot) is null)
            {
                issues.Add(new AssetIssue(AssetIssueSeverity.Error, "unknown-layer-anchor",
                    $"{context}: slot '{slot.Name}' anchors to '{anchor.AnchorSlot}', which is not a declared slot."));
            }

            if (slot is GarmentSlot { ExclusiveGroup: { } group })
            {
                if (exclusiveGroups.TryGetValue(group, out var owner))
                {
                    issues.Add(new AssetIssue(AssetIssueSeverity.Warning, "shared-exclusive-group",
                        $"{context}: garment slots '{owner}' and '{slot.Name}' share exclusive group '{group}'. " +
                        "That is allowed only when the two slots may hold alternatives of one another; " +
                        "otherwise one of them can never be worn together with the other."));
                }
                else
                {
                    exclusiveGroups[group] = slot.Name;
                }
            }

            if (slot is GarmentSlot garmentSlot)
            {
                foreach (var name in garmentSlot.HideSlots)
                {
                    if (body.FindSlot(name) is null)
                    {
                        issues.Add(new AssetIssue(AssetIssueSeverity.Error, "unknown-hide-slot",
                            $"{context}: garment slot '{slot.Name}' hides '{name}', which is not a declared slot."));
                    }
                    else if (string.Equals(name, slot.Name, StringComparison.Ordinal))
                    {
                        issues.Add(new AssetIssue(AssetIssueSeverity.Warning, "self-hide",
                            $"{context}: garment slot '{slot.Name}' lists itself in HideSlots, which has no effect."));
                    }
                }

                foreach (var name in garmentSlot.CoverSlots)
                {
                    if (body.FindSlot(name) is null)
                    {
                        issues.Add(new AssetIssue(AssetIssueSeverity.Error, "unknown-cover-slot",
                            $"{context}: garment slot '{slot.Name}' covers '{name}', which is not a declared slot."));
                    }
                }
            }
        }

        foreach (var item in wardrobe.All)
        {
            var target = body.FindSlot(item.SlotName);
            if (target is null)
            {
                issues.Add(new AssetIssue(AssetIssueSeverity.Error, "unknown-item-slot",
                    $"{context}: item '{item.Id}' targets slot '{item.SlotName}', which is not a declared slot."));
                continue;
            }

            if (target.Kind != SlotKind.Garment)
            {
                issues.Add(new AssetIssue(AssetIssueSeverity.Error, "item-in-body-slot",
                    $"{context}: item '{item.Id}' targets '{item.SlotName}', which is a body slot; " +
                    "body parts are variants of the body asset, not wardrobe items."));
            }
        }

        return issues;
    }
}
