using System;
using System.Collections.Generic;
using GdUnit4;
using GodotNodeExtension.Component.PaperDoll.Assets;
using GodotNodeExtension.Component.PaperDoll.Model;
using static GdUnit4.Assertions;

namespace GodotNodeExtension.Tests.PaperDoll;

/// <summary>
/// Regression cases for data and pose contracts that previously reported success while doing the
/// wrong thing.
/// </summary>
[TestSuite]
[RequireGodotRuntime]
public class ContractFixesTest
{
    [TestCase]
    public void RepeatedJointRequestsRespectTheAccumulatedLimit()
    {
        var skeleton = BuildBone("arm", new Vec2(0f, 0f), new Vec2(0f, 100f));
        skeleton.AddJoint(new Joint
        {
            Name = "hinge",
            BoneName = "arm",
            Position = Vec2.Zero,
            Dof = JointDof.Hinge,
            MinDegrees = -30f,
            MaxDegrees = 30f,
        });
        skeleton.Bind();

        AssertThat(skeleton.SetJointRotation("hinge", 20f)).IsTrue();
        AssertThat(skeleton.SetJointRotation("hinge", 20f)).IsTrue();
        AssertThat(JointAngle(skeleton)).IsEqualApprox(30f, 1e-3f);

        // Resetting clears the accumulated angle as well as the bone matrix, so the full range is
        // available again. Without that, a fresh pose after reset would start already clamped.
        skeleton.ResetPose();
        AssertThat(skeleton.SetJointRotation("hinge", -20f)).IsTrue();
        AssertThat(skeleton.SetJointRotation("hinge", -20f)).IsTrue();
        AssertThat(JointAngle(skeleton)).IsEqualApprox(-30f, 1e-3f);
    }

    [TestCase]
    public void TranslationBodyParametersAcceptSymmetricEndpointsAndApply()
    {
        var skeleton = BuildBone("bone", new Vec2(10f, 20f), new Vec2(10f, 120f));
        var parameters = new BodyParamSet();
        parameters.Declare(new BodyParamDef { Name = "shiftX", Min = -1f, Max = 1f, Default = 0f });
        parameters.Declare(new BodyParamDef { Name = "shiftY", Min = -1f, Max = 1f, Default = 0f });
        parameters.AddRule(new BodyParamRule
        {
            ParamName = "shiftX",
            BoneName = "bone",
            Kind = BodyParamKind.TranslateX,
            AtMin = -10f,
            AtMax = 10f,
        });
        parameters.AddRule(new BodyParamRule
        {
            ParamName = "shiftY",
            BoneName = "bone",
            Kind = BodyParamKind.TranslateY,
            AtMin = -10f,
            AtMax = 10f,
        });

        AssertThat(ContainsCode(parameters.Validate(skeleton, "test"), "degenerate-body-param")).IsFalse();

        parameters.Set("shiftX", -1f);
        parameters.Set("shiftY", 0.5f);
        parameters.Apply(skeleton);
        var deform = skeleton.FindBone("bone")!.LocalDeform;
        AssertThat(deform.E).IsEqualApprox(-10f, 1e-4f);
        AssertThat(deform.F).IsEqualApprox(5f, 1e-4f);
    }

    [TestCase]
    public void ManualWeightsOverrideTheAutomaticEnvelope()
    {
        var result = PaperDollAssets.Load(WeightedAsset("[[\"a\"],[\"a\"],[\"a\"]]", "[[1],[1],[1]]"));

        AssertThat(result.Succeeded).IsTrue();
        AssertThat(result.Issues.Count).IsEqual(0);
        var mesh = FirstRenderable(result.Body!).Mesh;
        foreach (var binding in mesh.Bindings)
        {
            AssertThat(binding.BoneIndices.Length).IsEqual(1);
            AssertThat(binding.BoneIndices[0]).IsEqual(result.Body!.Skeleton.IndexOfBone("a"));
        }
    }

    [TestCase]
    public void InvalidManualWeightsAreReportedAndFallBackToAutomaticBinding()
    {
        var unknown = PaperDollAssets.Load(WeightedAsset("[[\"ghost\"],[\"a\"],[\"a\"]]", "[[1],[1],[1]]"));
        AssertThat(ContainsCode(unknown.Issues, "unknown-weight-bone")).IsTrue();
        AssertThat(unknown.Body is not null).IsTrue();
        AssertThat(FirstRenderable(unknown.Body!).Mesh.Bindings.Length).IsEqual(3);

        var disallowed = PaperDollAssets.Load(
            WeightedAsset("[[\"b\"],[\"a\"],[\"a\"]]", "[[1],[1],[1]]", "[\"a\"]"));
        AssertThat(ContainsCode(disallowed.Issues, "weight-bone-not-allowed")).IsTrue();

        var wrongRow = PaperDollAssets.Load(
            WeightedAsset("[[\"a\",\"b\"],[\"a\"],[\"a\"]]", "[[1],[1],[1]]"));
        AssertThat(ContainsCode(wrongRow.Issues, "weights-row-length")).IsTrue();

        var emptyRow = PaperDollAssets.Load(WeightedAsset("[[],[\"a\"],[\"a\"]]", "[[],[1],[1]]"));
        AssertThat(ContainsCode(emptyRow.Issues, "weights-empty-row")).IsTrue();

        var wrongCount = PaperDollAssets.Load(WeightedAsset("[[\"a\"]]", "[[1]]"));
        AssertThat(ContainsCode(wrongCount.Issues, "weights-vertex-count")).IsTrue();
    }

    [TestCase]
    public void NegativeManualWeightsFailMeshValidation()
    {
        var result = PaperDollAssets.Load(
            WeightedAsset("[[\"a\"],[\"a\"],[\"a\"]]", "[[-1],[2],[1]]"));

        AssertThat(result.Succeeded).IsFalse();
        AssertThat(ContainsCode(result.Issues, "weights-negative")).IsTrue();
    }

    [TestCase]
    public void NonFiniteWeightsFailMeshValidation()
    {
        var mesh = new SkinnedMesh
        {
            Rest = [new Vec2(0f, 0f), new Vec2(1f, 0f), new Vec2(0f, 1f)],
            Bindings =
            [
                new SkinBinding { BoneIndices = [0], Weights = [float.NaN] },
                SkinBinding.Rigid(0),
                SkinBinding.Rigid(0),
            ],
            Triangles = [0, 1, 2],
        };

        var issues = mesh.Validate(BuildBone("bone", new Vec2(0f, 0f), new Vec2(0f, 10f)), "probe");
        AssertThat(ContainsCode(issues, "weights-not-finite")).IsTrue();
    }

    [TestCase]
    public void TiebreakOrdersSlotsSharingAnchorAndSideBeforeFallingBackToNames()
    {
        var body = new BaseBody
        {
            Name = "Ordering",
            Skeleton = BuildBone("base", new Vec2(0f, 0f), new Vec2(0f, 10f)),
            BodyParams = new BodyParamSet(),
        };
        body.AddSlot(BodySlot.Create("base", 10));
        body.AddSlot(new BodySlot
        {
            Name = "aaa",
            Kind = SlotKind.Body,
            Anchor = LayerAnchor.InFrontOf("base", 100),
        });
        body.AddSlot(new BodySlot
        {
            Name = "zzz",
            Kind = SlotKind.Body,
            Anchor = LayerAnchor.InFrontOf("base", -100),
        });
        body.AddRenderable(Part("base.A", "base"));
        body.AddRenderable(Part("aaa.A", "aaa"));
        body.AddRenderable(Part("zzz.A", "zzz"));

        var state = new CharacterState { BodyParams = body.BodyParams };
        var entries = OutfitResolver.Resolve(body, new Wardrobe(), state).Entries;
        var ids = new List<string>();
        foreach (var entry in entries)
        {
            ids.Add(entry.Renderable.Id);
        }

        // aaa sorts before zzz by name, but zzz declares the smaller tiebreak and must draw first.
        AssertThat(ids).ContainsExactly("base.A", "zzz.A", "aaa.A");
    }

    [TestCase]
    public void NullCollectionsProduceIssuesInsteadOfThrowing()
    {
        var nullFields = PaperDollAssets.Load("""
        {
          "formatVersion": 1,
          "name": "NullFields",
          "body": { "bones": null, "joints": null, "bodySlots": null }
        }
        """);
        AssertThat(ContainsCode(nullFields.Issues, "null-collection")).IsTrue();
        AssertThat(nullFields.Succeeded).IsFalse();

        var nullNested = PaperDollAssets.Load("""
        {
          "formatVersion": 1,
          "name": "NullNested",
          "body": {
            "bones": [{ "name": "root", "head": [0, 0], "tail": [0, 1] }],
            "bodySlots": [
              { "name": "first", "variants": null },
              { "name": "second", "variants": [{ "id": "second.A", "outline": null }] }
            ]
          }
        }
        """);
        AssertThat(ContainsCode(nullNested.Issues, "null-collection")).IsTrue();
        AssertThat(ContainsCode(nullNested.Issues, "null-object")).IsTrue();

        var nullWeights = PaperDollAssets.Load(WeightedAsset("null", "null"));
        AssertThat(ContainsCode(nullWeights.Issues, "null-collection")).IsTrue();
        AssertThat(nullWeights.Body is not null).IsTrue();
    }

    private static Skeleton BuildBone(string name, Vec2 head, Vec2 tail)
    {
        var skeleton = new Skeleton();
        skeleton.AddBone(new Bone { Name = name, Head = head, Tail = tail, IsDeformer = true });
        skeleton.Bind();
        return skeleton;
    }

    private static float JointAngle(Skeleton skeleton)
    {
        skeleton.Solve();
        var matrix = skeleton.Bones[0].SkinMatrix;
        return MathF.Atan2(matrix.B, matrix.A) * 180f / MathF.PI;
    }

    private static Renderable FirstRenderable(BaseBody body)
    {
        foreach (var renderable in body.Renderables)
        {
            return renderable;
        }

        throw new InvalidOperationException("The fixture produced no renderable.");
    }

    private static Renderable Part(string id, string slot) => new()
    {
        Id = id,
        SlotName = slot,
        Mesh = new SkinnedMesh
        {
            Rest = [new Vec2(0f, 0f), new Vec2(1f, 0f), new Vec2(0f, 1f)],
            Bindings = [SkinBinding.Rigid(0), SkinBinding.Rigid(0), SkinBinding.Rigid(0)],
            Triangles = [0, 1, 2],
        },
    };

    private static string WeightedAsset(string boneRows, string weightRows, string allowed = "[\"a\", \"b\"]")
        => $$"""
        {
          "formatVersion": 1,
          "name": "WeightedProbe",
          "body": {
            "designWidth": 200,
            "designHeight": 100,
            "bones": [
              { "name": "a", "head": [0, 0], "tail": [100, 0] },
              { "name": "b", "parent": "a", "head": [100, 0], "tail": [200, 0] }
            ],
            "bodySlots": [{
              "name": "part",
              "drawOrder": 1,
              "variants": [{
                "id": "part.A",
                "outline": { "points": [190, 10, 200, 0, 200, 20], "closed": true },
                "bones": {{allowed}},
                "colorSlots": ["skin"],
                "weights": { "bones": {{boneRows}}, "weights": {{weightRows}} }
              }]
            }]
          }
        }
        """;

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
}
