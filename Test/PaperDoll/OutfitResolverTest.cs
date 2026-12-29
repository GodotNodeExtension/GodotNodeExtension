using System;
using System.Collections.Generic;
using GodotNodeExtension.Component.PaperDoll.Model;
using GdUnit4;
using static GdUnit4.Assertions;

namespace GodotNodeExtension.Tests.PaperDoll;

/// <summary>
/// Behaviour specification for outfit assembly: which geometry survives a given set of worn items,
/// in what order, and what a garment is allowed to hide or cover.
/// </summary>
/// <remarks>
/// Assembly is the part of a doll system where "why is this hem in front of that skirt" bugs live, so
/// the resolver is deliberately a pure function and these tests pin its whole contract down without a
/// renderer, a scene or a frame loop.
/// </remarks>
[TestSuite]
[RequireGodotRuntime]
public class OutfitResolverTest
{
    // ───────────────────────── fixtures ─────────────────────────

    /// <summary>A minimal skeleton so meshes have something valid to bind to.</summary>
    private static Skeleton BuildSkeleton()
    {
        var skeleton = new Skeleton();
        skeleton.AddBone(new Bone { Name = "hips", ParentName = null, Head = new Vec2(500, 1000), Tail = new Vec2(500, 800) });
        skeleton.AddBone(new Bone { Name = "chest", ParentName = "hips", Head = new Vec2(500, 800), Tail = new Vec2(500, 600) });
        skeleton.Bind();
        return skeleton;
    }

    /// <summary>A triangle bound rigidly to a bone. Geometry is irrelevant here; only the binding is.</summary>
    private static SkinnedMesh TinyMesh(int boneIndex)
    {
        var rest = new Vec2[] { new(0, 0), new(10, 0), new(0, 10) };
        return new SkinnedMesh
        {
            Rest = rest,
            Bindings = [SkinBinding.Rigid(boneIndex), SkinBinding.Rigid(boneIndex), SkinBinding.Rigid(boneIndex)],
            Triangles = [0, 1, 2],
        };
    }

    private static Renderable Part(string id, string slotName) => new()
    {
        Id = id,
        SlotName = slotName,
        Mesh = TinyMesh(0),
    };

    /// <summary>
    /// Builds a body with two body slots (torso at 40, legs at 30) and three garment slots anchored
    /// around them: a top in front of the torso, a skirt behind the legs, shoes in front of everything.
    /// </summary>
    private static BaseBody BuildBody()
    {
        var body = new BaseBody
        {
            Name = "TestBody",
            Skeleton = BuildSkeleton(),
            BodyParams = new BodyParamSet(),
        };

        body.AddSlot(BodySlot.Create("torso", 40));
        body.AddSlot(BodySlot.Create("legs", 30));

        body.AddSlot(GarmentSlot.Create("top", LayerAnchor.InFrontOf("torso"), "upper"));
        body.AddSlot(GarmentSlot.Create("skirt", LayerAnchor.Behind("legs"), "lower"));
        body.AddSlot(GarmentSlot.Create("shoes", LayerAnchor.InFrontOf("legs"), "feet"));

        body.AddRenderable(Part("torso.A", "torso"));
        body.AddRenderable(Part("legs.A", "legs"));

        return body;
    }

    private static Wardrobe BuildWardrobe()
    {
        var wardrobe = new Wardrobe();
        wardrobe.Add(Part("top.A", "top"));
        wardrobe.Add(Part("top.B", "top"));
        wardrobe.Add(Part("skirt.short", "skirt"));
        wardrobe.Add(Part("skirt.long", "skirt"));
        wardrobe.Add(Part("shoes.A", "shoes"));
        return wardrobe;
    }

    private static CharacterState NewState(BaseBody body) => new() { BodyParams = body.BodyParams };

    // ───────────────────────── body slots ─────────────────────────

    [TestCase]
    public void BodySlotsAlwaysRenderTheirDefaultVariant()
    {
        var body = BuildBody();
        var resolution = OutfitResolver.Resolve(body, BuildWardrobe(), NewState(body));

        // A doll is never naked: with nothing equipped, every body slot still contributes.
        AssertThat(resolution.ContainsSlot("torso")).IsTrue();
        AssertThat(resolution.ContainsSlot("legs")).IsTrue();
        AssertThat(resolution.Entries.Count).IsEqual(2);
        AssertThat(resolution.EmptyGarmentSlots.Count).IsEqual(3);
    }

    [TestCase]
    public void SelectedBodyVariantReplacesTheDefault()
    {
        var body = BuildBody();
        body.AddRenderable(Part("torso.B", "torso"));

        var state = NewState(body);
        state.SelectBodyVariant("torso", "torso.B");

        var resolution = OutfitResolver.Resolve(body, BuildWardrobe(), state);

        AssertThat(resolution.Find("torso.B") is not null).IsTrue();
        AssertThat(resolution.Find("torso.A") is null).IsTrue();
    }

    [TestCase]
    public void SelectionNamingAVariantOfAnotherSlotIsIgnored()
    {
        var body = BuildBody();
        var state = NewState(body);
        // Selecting the legs variant for the torso slot must not draw legs geometry in the torso's
        // place; the default torso variant wins instead.
        state.SelectBodyVariant("torso", "legs.A");

        var resolution = OutfitResolver.Resolve(body, BuildWardrobe(), state);

        AssertThat(resolution.Find("torso.A") is not null).IsTrue();
        AssertThat(resolution.Find("legs.A") is not null).IsTrue();
    }

    [TestCase]
    public void SelectionNamingAnUnknownVariantFallsBackToTheDefault()
    {
        var body = BuildBody();
        var state = NewState(body);
        state.SelectBodyVariant("torso", "doesNotExist");

        var resolution = OutfitResolver.Resolve(body, BuildWardrobe(), state);

        AssertThat(resolution.Find("torso.A") is not null).IsTrue();
    }

    // ───────────────────────── equipping ─────────────────────────

    [TestCase]
    public void EquippingAddsTheItemAndUnequippingRemovesIt()
    {
        var body = BuildBody();
        var wardrobe = BuildWardrobe();
        var state = NewState(body);

        state.Equip("top", "top.A");
        var dressed = OutfitResolver.Resolve(body, wardrobe, state);
        AssertThat(dressed.Find("top.A") is not null).IsTrue();
        AssertThat(dressed.EmptyGarmentSlots.Count).IsEqual(2);

        state.Unequip("top");
        var stripped = OutfitResolver.Resolve(body, wardrobe, state);
        AssertThat(stripped.Find("top.A") is null).IsTrue();
        AssertThat(stripped.EmptyGarmentSlots.Count).IsEqual(3);
    }

    [TestCase]
    public void EquippingASecondItemInOneSlotReplacesTheFirst()
    {
        var body = BuildBody();
        var state = NewState(body);

        state.Equip("top", "top.A");
        state.Equip("top", "top.B");

        var resolution = OutfitResolver.Resolve(body, BuildWardrobe(), state);

        AssertThat(resolution.Find("top.A") is null).IsTrue();
        AssertThat(resolution.Find("top.B") is not null).IsTrue();
    }

    [TestCase]
    public void EquippingAnUnknownItemLeavesTheSlotEmptyInsteadOfThrowing()
    {
        var body = BuildBody();
        var state = NewState(body);
        state.Equip("top", "noSuchGarment");

        var resolution = OutfitResolver.Resolve(body, BuildWardrobe(), state);

        AssertThat(resolution.ContainsSlot("top")).IsFalse();
        AssertThat(resolution.EmptyGarmentSlots).Contains("top");
        // The rest of the doll must still resolve, so a bad identifier cannot blank the character.
        AssertThat(resolution.ContainsSlot("torso")).IsTrue();
    }

    [TestCase]
    public void OccupiedGarmentSlotsAreListedInStableOrder()
    {
        var body = BuildBody();
        var state = NewState(body);
        state.Equip("top", "top.A");
        state.Equip("shoes", "shoes.A");
        state.Equip("skirt", "skirt.short");

        // Ordinal order, not insertion order: save data must round-trip regardless of click order.
        AssertThat(state.OccupiedGarmentSlots()).ContainsExactly("shoes", "skirt", "top");
    }

    // ───────────────────────── hide and cover ─────────────────────────

    [TestCase]
    public void HidingASlotRemovesItFromTheRenderList()
    {
        var body = BuildBody();
        // Rebuild the skirt slot so a long skirt hides the legs.
        var skirt = GarmentSlot.Create("skirt", LayerAnchor.Behind("legs"), "lower");
        body.AddSlot(new GarmentSlot
        {
            Name = skirt.Name,
            Kind = SlotKind.Garment,
            Anchor = skirt.Anchor,
            ExclusiveGroup = skirt.ExclusiveGroup,
            HideSlots = ["legs"],
        });

        var state = NewState(body);
        state.Equip("skirt", "skirt.long");

        var wearing = OutfitResolver.Resolve(body, BuildWardrobe(), state);
        AssertThat(wearing.ContainsSlot("legs")).IsFalse();
        AssertThat(wearing.HiddenSlots).Contains("legs");

        state.Unequip("skirt");
        var bare = OutfitResolver.Resolve(body, BuildWardrobe(), state);
        AssertThat(bare.ContainsSlot("legs")).IsTrue();
    }

    [TestCase]
    public void CoveringKeepsTheSlotInTheListButMarksItNotDrawn()
    {
        var body = BuildBody();
        body.AddSlot(new GarmentSlot
        {
            Name = "top",
            Kind = SlotKind.Garment,
            Anchor = LayerAnchor.InFrontOf("torso"),
            ExclusiveGroup = "upper",
            CoverSlots = ["torso"],
        });

        var state = NewState(body);
        state.Equip("top", "top.A");

        var resolution = OutfitResolver.Resolve(body, BuildWardrobe(), state);

        // A waistband has to know where the untucked shirt ended even though the shirt is invisible,
        // so covered geometry stays in the list with the flag set rather than being dropped.
        var coveredEntry = resolution.Find("torso.A");
        AssertThat(coveredEntry is not null).IsTrue();
        AssertThat(coveredEntry!.Value.Covered).IsTrue();
        AssertThat(resolution.CoveredSlots).Contains("torso");
        AssertThat(ContainsName(resolution.HiddenSlots, "torso")).IsFalse();
    }

    [TestCase]
    public void AGarmentCanHideAnotherGarment()
    {
        var body = BuildBody();
        body.AddSlot(new GarmentSlot
        {
            Name = "shoes",
            Kind = SlotKind.Garment,
            Anchor = LayerAnchor.InFrontOf("legs"),
            ExclusiveGroup = "feet",
            HideSlots = ["top"],
        });

        var state = NewState(body);
        state.Equip("top", "top.A");
        state.Equip("shoes", "shoes.A");

        var resolution = OutfitResolver.Resolve(body, BuildWardrobe(), state);

        // The hide rule must apply regardless of which slot happens to be processed first.
        AssertThat(resolution.Find("top.A") is null).IsTrue();
        AssertThat(resolution.Find("shoes.A") is not null).IsTrue();
    }

    [TestCase]
    public void AGarmentHidingItsOwnSlotIsReportedAsHavingNoEffect()
    {
        var body = BuildBody();
        body.AddSlot(new GarmentSlot
        {
            Name = "top",
            Kind = SlotKind.Garment,
            Anchor = LayerAnchor.InFrontOf("torso"),
            ExclusiveGroup = "upper",
            HideSlots = ["top"],
        });

        var state = NewState(body);
        state.Equip("top", "top.A");

        var resolution = OutfitResolver.Resolve(body, BuildWardrobe(), state);

        // Hiding your own slot would make a worn garment invisible, which is never intended.
        AssertThat(resolution.Find("top.A") is not null).IsTrue();
        AssertThat(ContainsName(resolution.HiddenSlots, "top")).IsFalse();
    }

    // ───────────────────────── draw order ─────────────────────────

    [TestCase]
    public void EntriesAreOrderedBackToFrontByDrawOrder()
    {
        var body = BuildBody();
        var state = NewState(body);
        state.Equip("top", "top.A");
        state.Equip("skirt", "skirt.short");
        state.Equip("shoes", "shoes.A");

        var resolution = OutfitResolver.Resolve(body, BuildWardrobe(), state);
        var ids = new List<string>();
        foreach (var entry in resolution.Entries)
        {
            ids.Add(entry.Renderable.Id);
        }

        // legs 30, shirt behind the legs 29, torso 40, top in front of the torso 41, shoes in front of
        // the legs 31.
        AssertThat(ids).ContainsExactly("skirt.short", "legs.A", "shoes.A", "torso.A", "top.A");
    }

    [TestCase]
    public void AnchorOrderingFollowsTheAnchorRatherThanAnAbsoluteIndex()
    {
        var body = BuildBody();
        // The same garment slot, re-anchored in front of the torso instead of behind the legs. An
        // absolute z-index would need editing here; an anchor only needs the intent.
        body.AddSlot(new GarmentSlot
        {
            Name = "skirt",
            Kind = SlotKind.Garment,
            Anchor = LayerAnchor.InFrontOf("torso"),
            ExclusiveGroup = "lower",
        });

        var state = NewState(body);
        state.Equip("skirt", "skirt.short");

        var resolution = OutfitResolver.Resolve(body, BuildWardrobe(), state);
        var skirtOrder = resolution.Find("skirt.short")!.Value.DrawOrder;
        var torsoOrder = resolution.Find("torso.A")!.Value.DrawOrder;

        AssertThat(skirtOrder > torsoOrder).IsTrue();
    }

    [TestCase]
    public void TieBrokenBySlotNameKeepsTheOrderStableAcrossRuns()
    {
        var body = BuildBody();
        body.AddSlot(GarmentSlot.Create("apron", LayerAnchor.Behind("legs"), "lower"));

        var wardrobe = BuildWardrobe();
        wardrobe.Add(Part("apron.A", "apron"));

        var state = NewState(body);
        state.Equip("apron", "apron.A");
        state.Equip("skirt", "skirt.short");

        var first = OutfitResolver.Resolve(body, wardrobe, state);
        var second = OutfitResolver.Resolve(body, wardrobe, state);

        var firstIds = new List<string>();
        var secondIds = new List<string>();
        foreach (var entry in first.Entries)
        {
            firstIds.Add(entry.Renderable.Id);
        }

        foreach (var entry in second.Entries)
        {
            secondIds.Add(entry.Renderable.Id);
        }

        AssertThat(firstIds).ContainsExactly(secondIds.ToArray());
    }

    [TestCase]
    public void ACyclicAnchorChainFallsBackInsteadOfRecursingForever()
    {
        var body = BuildBody();
        body.AddSlot(GarmentSlot.Create("loopA", LayerAnchor.Behind("loopB"), "x"));
        body.AddSlot(GarmentSlot.Create("loopB", LayerAnchor.Behind("loopA"), "y"));

        var resolution = OutfitResolver.Resolve(body, BuildWardrobe(), NewState(body));

        // The chain is bogus but resolution must stay total and deterministic.
        AssertThat(resolution.ContainsSlot("torso")).IsTrue();
        AssertThat(resolution.Entries.Count).IsEqual(2);
    }

    // ───────────────────────── validation ─────────────────────────

    [TestCase]
    public void ValidationAcceptsAConsistentBodyAndWardrobe()
    {
        var issues = OutfitResolver.Validate(BuildBody(), BuildWardrobe());

        AssertThat(issues.Count).IsEqual(0);
    }

    [TestCase]
    public void ValidationReportsABodySlotWithNoVariant()
    {
        var body = BuildBody();
        body.AddSlot(BodySlot.Create("empty", 50));

        var issues = OutfitResolver.Validate(body, BuildWardrobe());

        AssertThat(ContainsCode(issues, "empty-body-slot")).IsTrue();
        AssertThat(FindMessage(issues, "empty-body-slot")).Contains("empty");
    }

    [TestCase]
    public void ValidationReportsADanglingLayerAnchor()
    {
        var body = BuildBody();
        body.AddSlot(GarmentSlot.Create("ghost", LayerAnchor.InFrontOf("noSuchSlot"), "ghost"));

        var issues = OutfitResolver.Validate(body, BuildWardrobe());

        AssertThat(ContainsCode(issues, "unknown-layer-anchor")).IsTrue();
        AssertThat(FindMessage(issues, "unknown-layer-anchor")).Contains("noSuchSlot");
    }

    [TestCase]
    public void ValidationReportsAHideTargetThatDoesNotExist()
    {
        var body = BuildBody();
        body.AddSlot(new GarmentSlot
        {
            Name = "top",
            Kind = SlotKind.Garment,
            Anchor = LayerAnchor.InFrontOf("torso"),
            ExclusiveGroup = "upper",
            HideSlots = ["noSuchRegion"],
        });

        var issues = OutfitResolver.Validate(body, BuildWardrobe());

        AssertThat(ContainsCode(issues, "unknown-hide-slot")).IsTrue();
        AssertThat(FindMessage(issues, "unknown-hide-slot")).Contains("noSuchRegion");
    }

    [TestCase]
    public void ValidationReportsAnItemTargetingAnUndeclaredSlot()
    {
        var body = BuildBody();
        var wardrobe = new Wardrobe();
        wardrobe.Add(Part("hat.A", "hat"));

        var issues = OutfitResolver.Validate(body, wardrobe);

        AssertThat(ContainsCode(issues, "unknown-item-slot")).IsTrue();
        AssertThat(FindMessage(issues, "unknown-item-slot")).Contains("hat");
    }

    [TestCase]
    public void ValidationReportsAnItemTargetingABodySlot()
    {
        var body = BuildBody();
        var wardrobe = new Wardrobe();
        // A body part belongs to the body asset as a variant, not to the wardrobe.
        wardrobe.Add(Part("torsoFromWardrobe", "torso"));

        var issues = OutfitResolver.Validate(body, wardrobe);

        AssertThat(ContainsCode(issues, "item-in-body-slot")).IsTrue();
    }

    [TestCase]
    public void ValidationWarnsWhenTwoGarmentSlotsShareAnExclusiveGroup()
    {
        var body = BuildBody();
        body.AddSlot(GarmentSlot.Create("top", LayerAnchor.InFrontOf("torso"), "upper"));
        body.AddSlot(GarmentSlot.Create("jacket", LayerAnchor.InFrontOf("top"), "upper"));

        var issues = OutfitResolver.Validate(body, BuildWardrobe());

        AssertThat(ContainsCode(issues, "shared-exclusive-group")).IsTrue();
    }

    [TestCase]
    public void ValidationWarnsWhenAGarmentHidesItsOwnSlot()
    {
        var body = BuildBody();
        body.AddSlot(new GarmentSlot
        {
            Name = "top",
            Kind = SlotKind.Garment,
            Anchor = LayerAnchor.InFrontOf("torso"),
            ExclusiveGroup = "upper",
            HideSlots = ["top"],
        });

        var issues = OutfitResolver.Validate(body, BuildWardrobe());

        AssertThat(ContainsCode(issues, "self-hide")).IsTrue();
    }

    private static bool ContainsName(IReadOnlyCollection<string> names, string name)
    {
        foreach (var candidate in names)
        {
            if (string.Equals(candidate, name, StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }

    private static bool ContainsCode(IReadOnlyList<AssetIssue> issues, string code)
    {
        foreach (var issue in issues)
        {
            if (string.Equals(issue.Code, code, StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }

    private static string FindMessage(IReadOnlyList<AssetIssue> issues, string code)
    {
        foreach (var issue in issues)
        {
            if (string.Equals(issue.Code, code, StringComparison.Ordinal))
            {
                return issue.Message;
            }
        }

        return string.Empty;
    }
}
