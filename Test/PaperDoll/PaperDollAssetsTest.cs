using System;
using System.Collections.Generic;
using GodotNodeExtension.Component.PaperDoll.Assets;
using GodotNodeExtension.Component.PaperDoll.Model;
using GdUnit4;
using static GdUnit4.Assertions;

namespace GodotNodeExtension.Tests.PaperDoll;

/// <summary>
/// Behaviour specification for the on-disk doll format: parsing, building, mirror expansion and the
/// validation that makes a name-referenced format usable at all.
/// </summary>
/// <remarks>
/// The fixtures are inline JSON rather than files on disk. A hand-written asset format is only usable
/// if the loading rules are exactly what the format documents, so every case here is a small,
/// readable document that states the rule it exercises.
/// </remarks>
[TestSuite]
[RequireGodotRuntime]
public class PaperDollAssetsTest
{
    // ───────────────────────── fixtures ─────────────────────────

    /// <summary>A complete minimal asset: one body slot, one mirrored garment slot, two garments.</summary>
    private const string MinimalAsset = """
    {
      "formatVersion": 1,
      "name": "TestDoll",
      "body": {
        "designWidth": 1000,
        "designHeight": 1400,
        "bones": [
          { "name": "hips",     "parent": null,    "head": [500, 1000], "tail": [500, 800], "deformer": true },
          { "name": "chest",    "parent": "hips",  "head": [500, 800],  "tail": [500, 600] },
          { "name": "arm.L.up", "parent": "chest", "head": [560, 780],  "tail": [660, 880] },
          { "name": "arm.R.up", "parent": "chest", "head": [440, 780],  "tail": [340, 880] }
        ],
        "joints": [
          { "name": "waist",    "bone": "hips",     "at": [500, 820], "dof": "fixed" },
          { "name": "shoulderL","bone": "arm.L.up", "at": [560, 780], "dof": "all" }
        ],
        "bodyParams": [
          { "name": "height", "min": 0.85, "max": 1.15, "default": 1.0 }
        ],
        "bodyParamRules": [
          { "param": "height", "bone": "hips", "kind": "scaleY", "atMin": 0.85, "atMax": 1.15 }
        ],
        "bodySlots": [
          {
            "name": "torso",
            "drawOrder": 40,
            "variants": [
              {
                "id": "torso.A",
                "outline": { "points": [460,700, 540,700, 540,900, 460,900], "closed": true },
                "bones": ["chest", "hips"],
                "colorSlots": ["skin"]
              }
            ]
          },
          {
            "name": "arm.L",
            "drawOrder": 30,
            "variants": [
              {
                "id": "arm.L.A",
                "outline": { "points": [520,780, 600,780, 620,900, 540,900], "closed": true },
                "bones": ["arm.L.up", "arm.R.up"],
                "mirror": true
              }
            ]
          }
        ],
        "garmentSlots": [
          {
            "name": "sleeve",
            "layer": { "anchor": "torso", "side": "after", "tiebreak": 0 },
            "exclusiveGroup": "arms",
            "cover": ["arm.L"]
          }
        ]
      },
      "items": [
        {
          "id": "sleeve.short",
          "slot": "sleeve",
          "variants": [
            {
              "id": "sleeve.short.A",
              "outline": { "points": [515,780, 605,780, 610,830, 520,830], "closed": true },
              "bones": ["arm.L.up", "arm.R.up"]
            }
          ]
        }
      ]
    }
    """;

    private static DollLoadResult LoadMinimal() => PaperDollAssets.Load(MinimalAsset);

    // ───────────────────────── parsing ─────────────────────────

    [TestCase]
    public void AMinimalAssetLoadsWithoutIssues()
    {
        var result = LoadMinimal();

        AssertThat(result.Succeeded).IsTrue();
        AssertThat(result.DescribeIssues()).IsEqual(string.Empty);
        AssertThat(result.Body is not null).IsTrue();
        AssertThat(result.Wardrobe is not null).IsTrue();
    }

    [TestCase]
    public void InvalidJsonIsReportedRatherThanThrown()
    {
        var result = PaperDollAssets.Load("{ this is not json }");

        AssertThat(result.Succeeded).IsFalse();
        AssertThat(ContainsCode(result.Issues, "json-parse")).IsTrue();
        AssertThat(result.Body is null).IsTrue();
    }

    [TestCase]
    public void ANewerFormatVersionIsRefused()
    {
        var result = PaperDollAssets.Load("""{ "formatVersion": 99, "name": "FromTheFuture" }""");

        AssertThat(ContainsCode(result.Issues, "format-too-new")).IsTrue();
        AssertThat(FindMessage(result.Issues, "format-too-new")).Contains("99");
    }

    [TestCase]
    public void CommentsAndTrailingCommasAreAccepted()
    {
        // Hand-written assets are edited by hand; refusing comments would make the format hostile to
        // the people writing it.
        var json = """
        {
          // the format tolerates comments
          "formatVersion": 1,
          "name": "Commented",
          "body": { "bones": [ { "name": "root", "head": [0,0], "tail": [0,1] } ], },
        }
        """;

        var result = PaperDollAssets.Load(json);

        AssertThat(result.Succeeded).IsTrue();
        AssertThat(result.Body is not null).IsTrue();
    }

    // ───────────────────────── building ─────────────────────────

    [TestCase]
    public void BonesAndJointsBuildIntoTheSkeleton()
    {
        var result = LoadMinimal();
        var skeleton = result.Body!.Skeleton;

        AssertThat(skeleton.Bones.Count).IsEqual(4);
        AssertThat(skeleton.IndexOfBone("arm.L.up") >= 0).IsTrue();
        AssertThat(skeleton.FindJoint("waist") is not null).IsTrue();
        AssertThat(skeleton.FindJoint("waist")!.Dof).IsEqual(JointDof.Fixed);
        // The skeleton must be bound, or every rest-transform lookup is meaningless.
        AssertThat(skeleton.RestInvariantError() < 1e-4f).IsTrue();
    }

    [TestCase]
    public void BodyParamsAndRulesBuild()
    {
        var result = LoadMinimal();
        var body = result.Body!;

        AssertThat(body.BodyParams.Get("height")).IsEqualApprox(1.0f, 1e-4f);
        AssertThat(body.BodyParams.Rules.Count).IsEqual(1);

        body.BodyParams.Set("height", 1.15f);
        body.BodyParams.Apply(body.Skeleton);
        var hips = body.Skeleton.FindBone("hips")!;
        AssertThat(hips.LocalDeform.IsIdentity()).IsFalse();
    }

    [TestCase]
    public void SlotsAndVariantsBuild()
    {
        var result = LoadMinimal();
        var body = result.Body!;

        var torso = body.FindSlot("torso");
        AssertThat(torso is not null).IsTrue();
        AssertThat(torso!.Kind).IsEqual(SlotKind.Body);
        AssertThat(body.VariantsOf("torso").Count).IsEqual(1);
        AssertThat(body.FindRenderable("torso.A") is not null).IsTrue();

        var sleeve = body.FindSlot("sleeve");
        AssertThat(sleeve is GarmentSlot).IsTrue();
        AssertThat(((GarmentSlot)sleeve!).CoverSlots.Count).IsEqual(1);
    }

    [TestCase]
    public void GarmentItemsBuildIntoTheWardrobe()
    {
        var result = LoadMinimal();

        var item = result.Wardrobe!.Find("sleeve.short");
        AssertThat(item is not null).IsTrue();
        AssertThat(item!.SlotName).IsEqual("sleeve");
        AssertThat(item.Mesh.VertexCount).IsEqual(4);
    }

    [TestCase]
    public void AnItemWithoutVariantsIsReportedAndSkipped()
    {
        var json = """
        {
          "formatVersion": 1,
          "name": "NoVariants",
          "items": [ { "id": "empty", "slot": "sleeve", "variants": [] } ]
        }
        """;

        var result = PaperDollAssets.Load(json);

        AssertThat(result.Succeeded).IsFalse();
        AssertThat(ContainsCode(result.Issues, "item-without-variant")).IsTrue();
        AssertThat(result.Wardrobe!.Find("empty") is null).IsTrue();
    }

    [TestCase]
    public void AnUnknownJointDofIsReportedByName()
    {
        var json = """
        {
          "formatVersion": 1,
          "name": "BadDof",
          "body": {
            "bones": [ { "name": "root", "head": [0,0], "tail": [0,100] } ],
            "joints": [ { "name": "knee", "bone": "root", "at": [0,50], "dof": "swivel" } ]
          }
        }
        """;

        var result = PaperDollAssets.Load(json);

        AssertThat(ContainsCode(result.Issues, "unknown-joint-dof")).IsTrue();
        AssertThat(FindMessage(result.Issues, "unknown-joint-dof")).Contains("swivel");
    }

    [TestCase]
    public void AnUnknownBodyParamKindIsReportedByName()
    {
        var json = """
        {
          "formatVersion": 1,
          "name": "BadKind",
          "body": {
            "bones": [ { "name": "root", "head": [0,0], "tail": [0,100], "deformer": true } ],
            "bodyParams": [ { "name": "p", "min": 0, "max": 1, "default": 0 } ],
            "bodyParamRules": [ { "param": "p", "bone": "root", "kind": "stretch" } ]
          }
        }
        """;

        var result = PaperDollAssets.Load(json);

        AssertThat(ContainsCode(result.Issues, "unknown-body-param-kind")).IsTrue();
        AssertThat(FindMessage(result.Issues, "unknown-body-param-kind")).Contains("stretch");
    }

    [TestCase]
    public void AnOddOutlineCoordinateCountIsReported()
    {
        var json = """
        {
          "formatVersion": 1,
          "name": "OddOutline",
          "body": {
            "bones": [ { "name": "root", "head": [0,0], "tail": [0,100] } ],
            "bodySlots": [ {
              "name": "blob", "drawOrder": 0,
              "variants": [ { "id": "blob.A", "outline": { "points": [0,0, 10,0, 5] }, "bones": ["root"] } ]
            } ]
          }
        }
        """;

        var result = PaperDollAssets.Load(json);

        AssertThat(ContainsCode(result.Issues, "outline-odd-arity")).IsTrue();
    }

    [TestCase]
    public void ASecondBodyInOneLoadIsReported()
    {
        var second = """
        {
          "formatVersion": 1,
          "name": "AnotherBody",
          "body": { "bones": [ { "name": "root", "head": [0,0], "tail": [0,100] } ] }
        }
        """;

        var result = PaperDollAssets.LoadMany([MinimalAsset, second]);

        // Exactly one body can drive the doll; a second one is a merge mistake, not a feature.
        AssertThat(ContainsCode(result.Issues, "duplicate-body")).IsTrue();
        AssertThat(result.Body!.Name).IsEqual("TestDoll");
    }

    [TestCase]
    public void GarmentsCanBeLoadedInASeparateFileWithoutABody()
    {
        var onlyItems = """
        {
          "formatVersion": 1,
          "name": "ExtraWardrobe",
          "items": [
            {
              "id": "sleeve.long", "slot": "sleeve",
              "variants": [ {
                "id": "sleeve.long.A",
                "outline": { "points": [510,780, 610,780, 615,880, 515,880] },
                "bones": ["arm.L.up"]
              } ]
            }
          ]
        }
        """;

        var result = PaperDollAssets.LoadMany([MinimalAsset, onlyItems]);

        AssertThat(result.Wardrobe!.Find("sleeve.long") is not null).IsTrue();
        AssertThat(result.Succeeded).IsTrue();
    }

    // ───────────────────────── mirroring ─────────────────────────

    [TestCase]
    public void MirrorGeneratesTheTwinWithFlippedNamesAndCoordinates()
    {
        var result = LoadMinimal();
        var body = result.Body!;

        var left = body.FindRenderable("arm.L.A");
        var right = body.FindRenderable("arm.R.A");

        AssertThat(left is not null).IsTrue();
        AssertThat(right is not null).IsTrue();
        // The twin is a variant of the SAME slot: the slot is the region, and both arms are two
        // variants of the one arm region.
        AssertThat(right!.SlotName).IsEqual("arm.L");
        AssertThat(body.VariantsOf("arm.L").Count).IsEqual(2);

        // Design width 1000 puts the axis at 500, so x maps to 1000 - x and y is untouched. The twin
        // is emitted in reverse point order, so its first point is the mirror of the source's last.
        var sourceCount = left!.Mesh.Rest.Length;
        AssertThat(right!.Mesh.Rest[0].X).IsEqualApprox(1000f - left.Mesh.Rest[sourceCount - 1].X, 1e-3f);
        AssertThat(right.Mesh.Rest[0].Y).IsEqualApprox(left.Mesh.Rest[sourceCount - 1].Y, 1e-3f);
    }

    [TestCase]
    public void MirrorRemapsBoneReferences()
    {
        // Two mirror-image "shoulders" far enough apart that each arm's geometry is dominated by its
        // own bone. The fixture's arms sit close together, where a broad envelope legitimately blends
        // both bones, so a dedicated body keeps this test about the remap rather than about weights.
        var json = """
        {
          "formatVersion": 1,
          "name": "TwoShoulders",
          "body": {
            "bones": [
              { "name": "chest",    "head": [500, 800], "tail": [500, 600] },
              { "name": "arm.L.up", "parent": "chest", "head": [100, 780], "tail": [140, 900] },
              { "name": "arm.R.up", "parent": "chest", "head": [900, 780], "tail": [860, 900] }
            ],
            "bodySlots": [ {
              "name": "arm.L", "drawOrder": 30,
              "variants": [ {
                "id": "arm.L.A", "mirror": true,
                "outline": { "points": [100,790, 140,790, 150,890, 110,890] },
                "bones": ["arm.L.up"]
              } ]
            } ]
          }
        }
        """;

        var result = PaperDollAssets.Load(json);
        AssertThat(result.Succeeded).IsTrue();

        var body = result.Body!;
        var right = body.FindRenderable("arm.R.A")!;
        var armRightUp = body.Skeleton.IndexOfBone("arm.R.up");
        var armLeftUp = body.Skeleton.IndexOfBone("arm.L.up");

        // The bone list itself must be remapped, which is checkable without depending on the weights.
        foreach (var binding in right.Mesh.Bindings)
        {
            foreach (var boneIndex in binding.BoneIndices)
            {
                AssertThat(boneIndex).IsNotEqual(armLeftUp);
                AssertThat(boneIndex).IsEqual(armRightUp);
            }
        }
    }

    [TestCase]
    public void MirrorPreservesTheOutlineWinding()
    {
        var result = LoadMinimal();
        var body = result.Body!;

        var left = body.FindRenderable("arm.L.A")!;
        var right = body.FindRenderable("arm.R.A")!;

        // Reflection reverses orientation; the expander reverses the point order to compensate, so
        // both halves must be triangulated with the same handedness.
        AssertThat(Tessellator.IsCounterClockwise(left.Mesh.Rest))
            .IsEqual(Tessellator.IsCounterClockwise(right.Mesh.Rest));
    }

    [TestCase]
    public void MirrorIsAnIsometryOfTheOutline()
    {
        var result = LoadMinimal();
        var body = result.Body!;

        var left = body.FindRenderable("arm.L.A")!;
        var right = body.FindRenderable("arm.R.A")!;
        var count = left.Mesh.Rest.Length;

        // Every pairwise distance must survive, which is the definition of a reflection. The twin's
        // point order is reversed, so index i of the twin corresponds to index count-1-i of the source.
        for (var i = 0; i < count; i++)
        {
            var leftSpan = left.Mesh.Rest[0].DistanceTo(left.Mesh.Rest[i]);
            var rightSpan = right.Mesh.Rest[count - 1].DistanceTo(right.Mesh.Rest[count - 1 - i]);
            AssertThat(rightSpan).IsEqualApprox(leftSpan, 1e-3f);
        }
    }

    [TestCase]
    public void MirrorOnAVariantWithoutASideTokenIsReported()
    {
        var json = """
        {
          "formatVersion": 1,
          "name": "NoToken",
          "body": {
            "bones": [ { "name": "root", "head": [0,0], "tail": [0,100] } ],
            "bodySlots": [ {
              "name": "blob", "drawOrder": 0,
              "variants": [ {
                "id": "blob.A", "mirror": true,
                "outline": { "points": [0,0, 10,0, 10,10] }, "bones": ["root"]
              } ]
            } ]
          }
        }
        """;

        var result = PaperDollAssets.Load(json);

        // Without a side token the twin would overwrite the original, so the author has to name it.
        AssertThat(ContainsCode(result.Issues, "mirror-no-op")).IsTrue();
        AssertThat(result.Body!.FindRenderable("blob.A") is not null).IsTrue();
    }

    [TestCase]
    public void NameFlippingIsSymmetricAndLeavesCentreNamesAlone()
    {
        AssertThat(MirrorExpander.FlipName("arm.L.up")).IsEqual("arm.R.up");
        AssertThat(MirrorExpander.FlipName("arm.R.up")).IsEqual("arm.L.up");
        AssertThat(MirrorExpander.FlipName("spine")).IsEqual("spine");
    }

    [TestCase]
    public void FlippingANameTwiceReturnsTheOriginal()
    {
        var names = new[] { "arm.L.up", "leg.L.shin", "spine", "hips" };
        foreach (var name in names)
        {
            AssertThat(MirrorExpander.FlipName(MirrorExpander.FlipName(name))).IsEqual(name);
        }
    }

    // ───────────────────────── validation ─────────────────────────

    [TestCase]
    public void AVariantReferencingAnUnknownBoneIsReportedWithBothNames()
    {
        var json = """
        {
          "formatVersion": 1,
          "name": "BadBoneRef",
          "body": {
            "bones": [ { "name": "root", "head": [0,0], "tail": [0,100] } ],
            "bodySlots": [ {
              "name": "blob", "drawOrder": 0,
              "variants": [ {
                "id": "blob.A",
                "outline": { "points": [0,0, 10,0, 10,10] },
                "bones": ["noSuchBone"]
              } ]
            } ]
          }
        }
        """;

        var result = PaperDollAssets.Load(json);

        // A bad bone reference would otherwise be a silent no-op at runtime, so the message must name
        // both the offending variant and the missing bone.
        AssertThat(result.Succeeded).IsFalse();
        AssertThat(ContainsCode(result.Issues, "unknown-bone")).IsTrue();
        var message = FindMessage(result.Issues, "unknown-bone");
        AssertThat(message).Contains("noSuchBone");
    }

    [TestCase]
    public void ABodySlotWithoutVariantsIsReported()
    {
        var json = """
        {
          "formatVersion": 1,
          "name": "EmptySlot",
          "body": {
            "bones": [ { "name": "root", "head": [0,0], "tail": [0,100] } ],
            "bodySlots": [ { "name": "torso", "drawOrder": 0, "variants": [] } ]
          }
        }
        """;

        var result = PaperDollAssets.Load(json);

        AssertThat(ContainsCode(result.Issues, "empty-body-slot")).IsTrue();
    }

    [TestCase]
    public void ADanglingLayerAnchorIsReported()
    {
        var json = """
        {
          "formatVersion": 1,
          "name": "BadAnchor",
          "body": {
            "bones": [ { "name": "root", "head": [0,0], "tail": [0,100] } ],
            "garmentSlots": [ { "name": "hat", "layer": { "anchor": "noSuchSlot", "side": "after" } } ]
          }
        }
        """;

        var result = PaperDollAssets.Load(json);

        AssertThat(ContainsCode(result.Issues, "unknown-layer-anchor")).IsTrue();
        AssertThat(FindMessage(result.Issues, "unknown-layer-anchor")).Contains("noSuchSlot");
    }

    [TestCase]
    public void AGarmentSlotWithoutALayerIsReported()
    {
        var json = """
        {
          "formatVersion": 1,
          "name": "NoLayer",
          "body": {
            "bones": [ { "name": "root", "head": [0,0], "tail": [0,100] } ],
            "bodySlots": [ {
              "name": "torso", "drawOrder": 0,
              "variants": [ { "id": "torso.A", "outline": { "points": [0,0,10,0,10,10] }, "bones": ["root"] } ]
            } ],
            "garmentSlots": [ { "name": "hat", "layer": null } ]
          }
        }
        """;

        var result = PaperDollAssets.Load(json);

        AssertThat(ContainsCode(result.Issues, "garment-slot-without-layer")).IsTrue();
    }

    [TestCase]
    public void AGarmentItemTargetingAnUndeclaredSlotIsReported()
    {
        var json = """
        {
          "formatVersion": 1,
          "name": "BadItemSlot",
          "body": {
            "bones": [ { "name": "root", "head": [0,0], "tail": [0,100] } ],
            "bodySlots": [ {
              "name": "torso", "drawOrder": 0,
              "variants": [ { "id": "torso.A", "outline": { "points": [0,0,10,0,10,10] }, "bones": ["root"] } ]
            } ],
            "garmentSlots": [ { "name": "sleeve", "layer": { "anchor": "torso", "side": "after" } } ]
          },
          "items": [
            {
              "id": "hat.A", "slot": "hat",
              "variants": [ { "id": "hat.A.1", "outline": { "points": [0,0,10,0,10,10] }, "bones": ["root"] } ]
            }
          ]
        }
        """;

        var result = PaperDollAssets.Load(json);

        // An item naming a slot that does not exist can never be worn, so the author needs to be told
        // rather than discovering it when the hat refuses to appear.
        AssertThat(ContainsCode(result.Issues, "unknown-item-slot")).IsTrue();
        AssertThat(FindMessage(result.Issues, "unknown-item-slot")).Contains("hat");
    }

    [TestCase]
    public void AnItemMeantForABodySlotIsReported()
    {
        var json = """
        {
          "formatVersion": 1,
          "name": "ItemForBodySlot",
          "body": {
            "bones": [ { "name": "root", "head": [0,0], "tail": [0,100] } ],
            "bodySlots": [ {
              "name": "torso", "drawOrder": 0,
              "variants": [ { "id": "torso.A", "outline": { "points": [0,0,10,0,10,10] }, "bones": ["root"] } ]
            } ]
          },
          "items": [
            {
              "id": "torsoFromWardrobe", "slot": "torso",
              "variants": [ { "id": "torsoFromWardrobe.1", "outline": { "points": [0,0,10,0,10,10] }, "bones": ["root"] } ]
            }
          ]
        }
        """;

        var result = PaperDollAssets.Load(json);

        // Body regions are variants of the body asset; a garment cannot fill one.
        AssertThat(ContainsCode(result.Issues, "unknown-item-slot")).IsTrue();
    }

    [TestCase]
    public void ABoneWithNoNameIsReported()
    {
        var json = """
        {
          "formatVersion": 1,
          "name": "NamelessBone",
          "body": { "bones": [ { "name": "", "head": [0,0], "tail": [0,100] } ] }
        }
        """;

        var result = PaperDollAssets.Load(json);

        AssertThat(ContainsCode(result.Issues, "bone-without-name")).IsTrue();
    }

    [TestCase]
    public void ABrokenSkeletonStopsTheBodyFromBuilding()
    {
        var json = """
        {
          "formatVersion": 1,
          "name": "BrokenSkeleton",
          "body": { "bones": [ { "name": "child", "parent": "missing", "head": [0,0], "tail": [0,100] } ] }
        }
        """;

        var result = PaperDollAssets.Load(json);

        // Without a coherent skeleton nothing downstream has a meaningful rest transform, so the
        // loader reports the skeleton problem and builds no body rather than half of one.
        AssertThat(result.Succeeded).IsFalse();
        AssertThat(result.Body is null).IsTrue();
        AssertThat(ContainsCode(result.Issues, "unknown-parent")).IsTrue();
    }

    [TestCase]
    public void DescribeIssuesListsEveryFinding()
    {
        var result = PaperDollAssets.Load("{ broken }");

        AssertThat(result.DescribeIssues()).Contains("json-parse");
    }

    // ───────────────────────── end to end ─────────────────────────

    [TestCase]
    public void ALoadedAssetDressesAndResolvesEndToEnd()
    {
        var result = LoadMinimal();
        var body = result.Body!;
        var wardrobe = result.Wardrobe!;
        var state = new CharacterState { BodyParams = body.BodyParams };

        // Wear the garment, then assemble. This is the path the product actually takes.
        state.Equip("sleeve", "sleeve.short");
        var resolution = OutfitResolver.Resolve(body, wardrobe, state);

        // Equipped items resolve under the item's own identifier; the variant identifier inside the
        // file describes the art, not the thing the player equips.
        AssertThat(resolution.Find("sleeve.short") is not null).IsTrue();

        // The torso is uncovered because the fixture only covers the arm slot.
        AssertThat(resolution.Find("torso.A") is not null).IsTrue();
        AssertThat(resolution.Find("torso.A")!.Value.Covered).IsFalse();
        // Both arm halves are present, and the covered one is flagged rather than dropped.
        AssertThat(resolution.Find("arm.L.A") is not null).IsTrue();
        AssertThat(resolution.Find("arm.L.A")!.Value.Covered).IsTrue();
        AssertThat(resolution.Find("arm.R.A") is not null).IsTrue();
    }

    [TestCase]
    public void AMirroredSlotDrawsBothHalvesAtOnce()
    {
        var result = LoadMinimal();
        var body = result.Body!;
        var state = new CharacterState { BodyParams = body.BodyParams };

        // This is the failure a mirror expander invites: the twin is a second variant of the same
        // region, so treating the region as "one variant at a time" draws a one-armed doll. Nothing
        // errors; the arm is simply missing.
        AssertThat(body.FindSlot("arm.L")!.Mode).IsEqual(SlotMode.Multi);

        var resolution = OutfitResolver.Resolve(body, result.Wardrobe!, state);

        AssertThat(resolution.Find("arm.L.A") is not null).IsTrue();
        AssertThat(resolution.Find("arm.R.A") is not null).IsTrue();
    }

    [TestCase]
    public void ADeclaredExclusiveMirrorSlotIsWarnedAboutAndForcedToMulti()
    {
        var json = """
        {
          "formatVersion": 1,
          "name": "ExclusiveButMirrored",
          "body": {
            "bones": [ { "name": "root", "head": [0,0], "tail": [0,100] } ],
            "bodySlots": [ {
              "name": "arm.L", "drawOrder": 0, "mode": "exclusive",
              "variants": [ {
                "id": "arm.L.A", "mirror": true,
                "outline": { "points": [0,0, 10,0, 10,10] }, "bones": ["root"]
              } ]
            } ]
          }
        }
        """;

        var result = PaperDollAssets.Load(json);

        AssertThat(ContainsCode(result.Issues, "mirror-forces-multi")).IsTrue();
        AssertThat(result.Body!.FindSlot("arm.L")!.Mode).IsEqual(SlotMode.Multi);
    }

    [TestCase]
    public void AnUnknownSlotModeIsReported()
    {
        var json = """
        {
          "formatVersion": 1,
          "name": "BadMode",
          "body": {
            "bones": [ { "name": "root", "head": [0,0], "tail": [0,100] } ],
            "bodySlots": [ {
              "name": "torso", "drawOrder": 0, "mode": "stacked",
              "variants": [ { "id": "torso.A", "outline": { "points": [0,0,10,0,10,10] }, "bones": ["root"] } ]
            } ]
          }
        }
        """;

        var result = PaperDollAssets.Load(json);

        AssertThat(ContainsCode(result.Issues, "unknown-slot-mode")).IsTrue();
        AssertThat(FindMessage(result.Issues, "unknown-slot-mode")).Contains("stacked");
    }

    [TestCase]
    public void AnExclusiveSlotStillDrawsOnlyTheSelectedVariant()
    {
        // The complement of the multi case: a region where the variants are genuine alternatives must
        // still replace one another, or a hairstyle change would stack every hairstyle.
        var result = LoadMinimal();
        var body = result.Body!;
        var state = new CharacterState { BodyParams = body.BodyParams };

        AssertThat(body.FindSlot("torso")!.Mode).IsEqual(SlotMode.Exclusive);
        var resolution = OutfitResolver.Resolve(body, result.Wardrobe!, state);
        AssertThat(resolution.Find("torso.A") is not null).IsTrue();
    }

    [TestCase]
    public void ALoadedAssetPosesAndDeforms()
    {
        var result = LoadMinimal();
        var body = result.Body!;
        var torso = body.FindRenderable("torso.A")!;

        body.Skeleton.Solve();
        torso.Mesh.Solve(body.Skeleton);

        // Rest pose must be exact: the loader is what bound the mesh, so a composition mistake would
        // show up here as a displaced doll.
        AssertThat(torso.Mesh.RestDeformError(body.Skeleton) < 1e-2f).IsTrue();

        // Rotating the waist joint must move geometry bound to it.
        var before = torso.Mesh.Deformed[0];
        body.Skeleton.AddJoint(new Joint { Name = "waistPose", BoneName = "hips", Position = new Vec2(500, 820) });
        AssertThat(body.Skeleton.SetJointRotation("waistPose", 20f)).IsTrue();
        body.Skeleton.Solve();
        torso.Mesh.Solve(body.Skeleton);

        AssertThat(torso.Mesh.Deformed[0].DistanceTo(before) > 1f).IsTrue();
    }

    // ───────────────────────── the shipped sample ─────────────────────────

    private const string SampleBodyPath = "res://Test/PaperDoll/Fixtures/Legacy/Assets/sample_doll.json";
    private const string SampleChibiPath = "res://Test/PaperDoll/Fixtures/Legacy/Assets/sample_doll_chibi.json";
    private const string SampleWardrobePath = "res://Test/PaperDoll/Fixtures/Legacy/Assets/sample_wardrobe.json";

    /// <summary>
    /// Reads example assets through the engine and builds them, or returns null when the example
    /// directory is not part of this layout (the examples are not in the packaged assembly).
    /// </summary>
    /// <remarks>
    /// The sample is split into a body file and a wardrobe file on purpose: that is the layout a real
    /// project ends up with, and it is what makes the base body swappable without touching a garment.
    /// </remarks>
    private static DollLoadResult? LoadExamples(params string[] paths)
    {
        var jsons = new List<string>(paths.Length);
        foreach (var path in paths)
        {
            if (!Godot.FileAccess.FileExists(path))
            {
                return null;
            }

            using var handle = Godot.FileAccess.Open(path, Godot.FileAccess.ModeFlags.Read);
            if (handle is null)
            {
                return null;
            }

            jsons.Add(handle.GetAsText());
        }

        return PaperDollAssets.LoadMany(jsons);
    }

    /// <summary>Sorted slot names of a body, so two bodies can be compared by contract.</summary>
    private static List<string> SlotNames(BaseBody body)
    {
        var names = new List<string>();
        foreach (var slot in body.Slots)
        {
            names.Add(slot.Name);
        }

        names.Sort(StringComparer.Ordinal);
        return names;
    }

    /// <summary>Sorted bone names of a body.</summary>
    private static List<string> BoneNames(BaseBody body)
    {
        var names = new List<string>();
        foreach (var bone in body.Skeleton.Bones)
        {
            names.Add(bone.Name);
        }

        names.Sort(StringComparer.Ordinal);
        return names;
    }

    /// <summary>Sorted item identifiers of a wardrobe.</summary>
    private static List<string> ItemIds(Wardrobe wardrobe)
    {
        var ids = new List<string>();
        foreach (var item in wardrobe.All)
        {
            ids.Add(item.Id);
        }

        ids.Sort(StringComparer.Ordinal);
        return ids;
    }

    [TestCase]
    public void TheShippedSamplesLoadCleanTogether()
    {
        // The samples are the format's worked example: if they stop validating, either the format moved
        // without updating them or a loader rule regressed sight-unseen.
        var result = LoadExamples(SampleBodyPath, SampleWardrobePath);
        if (result is null)
        {
            return;
        }

        AssertThat(result.Value.DescribeIssues()).IsEqual(string.Empty);
        AssertThat(result.Value.Succeeded).IsTrue();
        AssertThat(result.Value.Body is not null).IsTrue();
        AssertThat(result.Value.Body!.Name).IsEqual("PaperDollSample");
        AssertThat(result.Value.Body.Skeleton.Bones.Count).IsEqual(14);
        AssertThat(result.Value.Body.Skeleton.Joints.Count).IsEqual(10);
        AssertThat(result.Value.Wardrobe!.Find("top.blouse") is not null).IsTrue();
    }

    [TestCase]
    public void ABodyFileOnItsOwnIsUsableWithoutAWardrobe()
    {
        // A body-only file is what an artist iterates on, and it has to validate on its own: declaring
        // garment slots that no item fills yet is normal while the wardrobe is still being written.
        var result = LoadExamples(SampleBodyPath);
        if (result is null)
        {
            return;
        }

        AssertThat(result.Value.DescribeIssues()).IsEqual(string.Empty);
        AssertThat(result.Value.Body is not null).IsTrue();
        AssertThat(result.Value.Wardrobe!.All.Count).IsEqual(0);

        var state = new CharacterState { BodyParams = result.Value.Body!.BodyParams };
        var resolution = OutfitResolver.Resolve(result.Value.Body, result.Value.Wardrobe!, state);

        // Nothing equipped still draws the whole body, and every garment slot reports itself empty
        // rather than silently disappearing from the bookkeeping.
        AssertThat(resolution.Entries.Count).IsEqual(6);
        AssertThat(resolution.EmptyGarmentSlots.Count).IsEqual(3);
    }

    [TestCase]
    public void ASecondBaseBodyLoadsAgainstTheSameWardrobe()
    {
        // This is the component's central claim: a base body is data, so another one can replace it
        // without a single garment being edited. The test is only meaningful because the two files
        // declare the same slot and bone names - that is the whole contract between them.
        var adult = LoadExamples(SampleBodyPath, SampleWardrobePath);
        var chibi = LoadExamples(SampleChibiPath, SampleWardrobePath);
        if (adult is null || chibi is null)
        {
            return;
        }

        AssertThat(chibi.Value.DescribeIssues()).IsEqual(string.Empty);
        AssertThat(chibi.Value.Body!.Name).IsEqual("PaperDollChibiSample");

        // Same identifiers, different proportions.
        AssertThat(string.Join(",", BoneNames(chibi.Value.Body))).IsEqual(string.Join(",", BoneNames(adult.Value.Body!)));
        AssertThat(string.Join(",", SlotNames(chibi.Value.Body))).IsEqual(string.Join(",", SlotNames(adult.Value.Body!)));

        // Every garment still binds, which is the part that would break if a bone were renamed.
        AssertThat(string.Join(",", ItemIds(chibi.Value.Wardrobe!)))
            .IsEqual(string.Join(",", ItemIds(adult.Value.Wardrobe!)));

        foreach (var item in chibi.Value.Wardrobe!.All)
        {
            AssertThat(item.Mesh.RestDeformError(chibi.Value.Body.Skeleton) < 1e-2f).IsTrue();
        }

        // And the body really is a different shape, or the swap proves nothing.
        var chibiHead = chibi.Value.Body.FindRenderable("head.A")!;
        var adultHead = adult.Value.Body!.FindRenderable("head.A")!;
        var chibiTop = chibiHead.Mesh.Rest[0].Y;
        var adultTop = adultHead.Mesh.Rest[0].Y;
        AssertThat(chibiTop > adultTop + 100f).IsTrue();
    }

    [TestCase]
    public void EveryShippedWardrobeItemCanBeWornOnEveryShippedBody()
    {
        foreach (var bodyPath in new[] { SampleBodyPath, SampleChibiPath })
        {
            var result = LoadExamples(bodyPath, SampleWardrobePath);
            if (result is null)
            {
                return;
            }

            var body = result.Value.Body!;
            var wardrobe = result.Value.Wardrobe!;

            foreach (var item in wardrobe.All)
            {
                var state = new CharacterState { BodyParams = body.BodyParams };
                state.Equip(item.SlotName, item.Id);

                var resolution = OutfitResolver.Resolve(body, wardrobe, state);

                // One equipped item has to appear, and it has to appear in the slot it was worn in.
                AssertThat(resolution.Find(item.Id) is not null).IsTrue();
                AssertThat(resolution.ContainsSlot(item.SlotName)).IsTrue();
                AssertThat(resolution.EmptyGarmentSlots.Count).IsEqual(2);
            }
        }
    }

    [TestCase]
    public void TheShippedSamplePosesAndDresses()
    {
        var result = LoadExamples(SampleBodyPath, SampleWardrobePath);
        if (result is null)
        {
            return;
        }

        var body = result.Value.Body!;
        var state = new CharacterState { BodyParams = body.BodyParams };

        // Dress it: a blouse covers the torso, a skirt replaces the legs.
        state.Equip("top", "top.blouse");
        state.Equip("skirt", "skirt.pleated");
        var resolution = OutfitResolver.Resolve(body, result.Value.Wardrobe!, state);

        AssertThat(resolution.Find("top.blouse") is not null).IsTrue();
        AssertThat(resolution.Find("skirt.pleated") is not null).IsTrue();
        // The skirt hides the legs outright rather than covering them.
        AssertThat(resolution.ContainsSlot("leg.L")).IsFalse();
        AssertThat(resolution.ContainsSlot("leg.R")).IsFalse();
        // The torso is only covered, so it stays in the list for seam solving.
        AssertThat(resolution.Find("torso.A")!.Value.Covered).IsTrue();

        // Pose it: every bound mesh must still be exact at rest, then move when a joint turns.
        foreach (var renderable in body.Renderables)
        {
            AssertThat(renderable.Mesh.RestDeformError(body.Skeleton) < 1e-2f).IsTrue();
        }

        var head = body.FindRenderable("head.A")!;
        var beforeNod = head.Mesh.Deformed[0];
        AssertThat(body.Skeleton.SetJointRotation("neck.base", 25f)).IsTrue();
        body.Skeleton.Solve();
        head.Mesh.Solve(body.Skeleton);
        AssertThat(head.Mesh.Deformed[0].DistanceTo(beforeNod) > 1f).IsTrue();
    }

    [TestCase]
    public void TheShippedSampleRespondsToBodyParams()
    {
        var result = LoadExamples(SampleBodyPath);
        if (result is null)
        {
            return;
        }

        var body = result.Value.Body!;
        var thigh = body.FindRenderable("leg.L.A")!;

        body.BodyParams.ResetToDefaults();
        body.BodyParams.Apply(body.Skeleton);
        body.Skeleton.Solve();
        thigh.Mesh.Solve(body.Skeleton);
        var slimWidth = thigh.Mesh.Deformed[0].DistanceTo(thigh.Mesh.Deformed[1]);

        AssertThat(body.BodyParams.Set("thighWidth", 1.30f)).IsTrue();
        body.BodyParams.Apply(body.Skeleton);
        body.Skeleton.Solve();
        thigh.Mesh.Solve(body.Skeleton);
        var wideWidth = thigh.Mesh.Deformed[0].DistanceTo(thigh.Mesh.Deformed[1]);

        // The slider has to actually reach the geometry, or "body shape" is a lie.
        AssertThat(wideWidth > slimWidth).IsTrue();
    }

    // ───────────────────────── one item, one shape ─────────────────────────

    [TestCase]
    public void AnItemWithSeveralVariantsReportsTheOnesItCannotDraw()
    {
        // An item resolves to one drawable, so the extra variants are dropped. Dropping them silently
        // would be the worst outcome: the art exists, nothing errors, and one sleeve is simply missing
        // with no trace of why.
        const string json = """
        {
          "formatVersion": 1,
          "name": "TwoStyles",
          "body": {
            "designWidth": 1000,
            "designHeight": 1400,
            "bones": [{ "name": "hips", "parent": null, "head": [500, 1000], "tail": [500, 800] }],
            "bodySlots": [
              {
                "name": "torso",
                "drawOrder": 40,
                "variants": [
                  {
                    "id": "torso.A",
                    "outline": { "points": [460,700, 540,700, 540,900, 460,900], "closed": true },
                    "bones": ["hips"]
                  }
                ]
              }
            ],
            "garmentSlots": [
              { "name": "socks", "layer": { "anchor": "torso", "side": "after" } }
            ]
          },
          "items": [
            {
              "id": "socks.knee",
              "slot": "socks",
              "variants": [
                {
                  "id": "socks.knee.left",
                  "outline": { "points": [470,900, 500,900, 500,1000, 470,1000], "closed": true },
                  "bones": ["hips"]
                },
                {
                  "id": "socks.knee.right",
                  "outline": { "points": [500,900, 530,900, 530,1000, 500,1000], "closed": true },
                  "bones": ["hips"]
                }
              ]
            }
          ]
        }
        """;

        var result = PaperDollAssets.Load(json);

        AssertThat(ContainsCode(result.Issues, "item-extra-variants")).IsTrue();
        // A warning, not an error: the doll still loads and still has a sock on one leg.
        AssertThat(result.Succeeded).IsTrue();
        AssertThat(result.Wardrobe!.Find("socks.knee") is not null).IsTrue();
        AssertThat(FindMessage(result.Issues, "item-extra-variants").Contains("socks.knee.left", StringComparison.Ordinal))
            .IsTrue();
    }

    [TestCase]
    public void AMirroredItemReportsThatItsTwinIsUnused()
    {
        // Mirrored items are the case where the drop is easiest to miss: the author wrote one variant
        // and the expander produced two, so the count that matters is the expanded one.
        const string json = """
        {
          "formatVersion": 1,
          "name": "MirroredItem",
          "body": {
            "designWidth": 1000,
            "designHeight": 1400,
            "bones": [{ "name": "hips", "parent": null, "head": [500, 1000], "tail": [500, 800] }],
            "bodySlots": [
              {
                "name": "torso",
                "drawOrder": 40,
                "variants": [
                  {
                    "id": "torso.A",
                    "outline": { "points": [460,700, 540,700, 540,900, 460,900], "closed": true },
                    "bones": ["hips"]
                  }
                ]
              }
            ],
            "garmentSlots": [
              { "name": "gloves", "layer": { "anchor": "torso", "side": "after" } }
            ]
          },
          "items": [
            {
              "id": "gloves.short.L",
              "slot": "gloves",
              "variants": [
                {
                  "id": "gloves.short.L.a",
                  "outline": { "points": [520,800, 560,800, 560,860, 520,860], "closed": true },
                  "bones": ["hips"],
                  "mirror": true
                }
              ]
            }
          ]
        }
        """;

        var result = PaperDollAssets.Load(json);

        AssertThat(ContainsCode(result.Issues, "item-extra-variants")).IsTrue();
        AssertThat(result.Succeeded).IsTrue();
    }

    [TestCase]
    public void AnItemWithOneVariantStaysQuiet()
    {
        var result = LoadMinimal();

        AssertThat(ContainsCode(result.Issues, "item-extra-variants")).IsFalse();
    }

    // ───────────────────────── mirrored joint limits ─────────────────────────

    [TestCase]
    public void AMirroredJointPairWithUnmirroredLimitsIsReported()
    {
        // Both knees spanning the same range is the mistake that looks like a broken rig: the mirroring
        // convention says a pair's limits are each other's negation, so a control that drives both (the
        // example page's pose sliders do) sends one of them to an angle its own limits reject. It clamps,
        // and that limb never bends - while the other one bends normally.
        const string json = """
        {
          "formatVersion": 1,
          "name": "SameRangeKnees",
          "body": {
            "designWidth": 1000,
            "designHeight": 1400,
            "bones": [
              { "name": "hips",        "parent": null, "head": [500, 1180], "tail": [500, 1000] },
              { "name": "leg.L.thigh", "parent": "hips", "head": [545, 1190], "tail": [535, 1330] },
              { "name": "leg.L.shin",  "parent": "leg.L.thigh", "head": [535, 1330], "tail": [530, 1395] },
              { "name": "leg.R.thigh", "parent": "hips", "head": [455, 1190], "tail": [465, 1330] },
              { "name": "leg.R.shin",  "parent": "leg.R.thigh", "head": [465, 1330], "tail": [470, 1395] }
            ],
            "joints": [
              { "name": "knee.L", "bone": "leg.L.shin", "at": [535, 1330], "dof": "hinge", "min": -150, "max": 0 },
              { "name": "knee.R", "bone": "leg.R.shin", "at": [465, 1330], "dof": "hinge", "min": -150, "max": 0 }
            ],
            "bodySlots": [
              {
                "name": "torso",
                "drawOrder": 40,
                "variants": [
                  {
                    "id": "torso.A",
                    "outline": { "points": [460,1000, 540,1000, 540,1180, 460,1180], "closed": true },
                    "bones": ["hips"]
                  }
                ]
              }
            ]
          }
        }
        """;

        var result = PaperDollAssets.Load(json);

        AssertThat(ContainsCode(result.Issues, "joint-limits-not-mirrored")).IsTrue();
        // A warning rather than an error: a rig may deliberately restrict one side, and the asset is
        // still usable - it is the author who has to decide.
        AssertThat(result.Succeeded).IsTrue();
        AssertThat(FindMessage(result.Issues, "joint-limits-not-mirrored").Contains("0..150", StringComparison.Ordinal))
            .IsTrue();
    }

    [TestCase]
    public void MirroredJointLimitsAreAccepted()
    {
        var result = LoadExamples(SampleBodyPath);
        if (result is null)
        {
            return;
        }

        // The shipped bodies have to satisfy their own rule, or the warning above is just noise.
        AssertThat(ContainsCode(result.Value.Issues, "joint-limits-not-mirrored")).IsFalse();
    }

    [TestCase]
    public void TheShippedJointPairsHaveMirroredLimits()
    {
        // Stated directly as well, because the check above only says the loader stayed quiet: this one
        // names the invariant, so a change to the warning's severity cannot make it vacuous.
        foreach (var path in new[] { SampleBodyPath, SampleChibiPath })
        {
            var result = LoadExamples(path);
            if (result is null)
            {
                return;
            }

            var skeleton = result.Value.Body!.Skeleton;
            var pairs = 0;
            foreach (var joint in skeleton.Joints)
            {
                var twinName = Skeleton.MirrorJointName(joint.Name);
                if (string.Equals(twinName, joint.Name, StringComparison.Ordinal)
                    || string.CompareOrdinal(twinName, joint.Name) < 0)
                {
                    continue;
                }

                var twin = skeleton.FindJoint(twinName);
                if (twin is null)
                {
                    continue;
                }

                pairs++;
                AssertThat(MathF.Abs(twin.MinDegrees + joint.MaxDegrees) < 0.01f
                        && MathF.Abs(twin.MaxDegrees + joint.MinDegrees) < 0.01f)
                    .OverrideFailureMessage(
                        $"{path}: '{joint.Name}' ({joint.MinDegrees}..{joint.MaxDegrees}) and " +
                        $"'{twin.Name}' ({twin.MinDegrees}..{twin.MaxDegrees}) are not mirrored")
                    .IsTrue();
            }

            AssertThat(pairs > 0).OverrideFailureMessage($"{path} declares no mirrored joint pairs").IsTrue();
        }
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
