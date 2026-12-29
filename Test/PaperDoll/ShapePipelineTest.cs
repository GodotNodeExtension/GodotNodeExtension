using System;
using System.Collections.Generic;
using Godot;
using GodotNodeExtension.Component.PaperDoll.Assets;
using GodotNodeExtension.Component.PaperDoll.Model;
using GdUnit4;
using static GdUnit4.Assertions;

namespace GodotNodeExtension.Tests.PaperDoll;

/// <summary>
/// Behaviour specification for the body-shape pipeline: that the sliders reshape the doll instead of
/// folding it onto the design-space origin, and that "default" means the rest pose.
/// </summary>
/// <remarks>
/// <para>
/// Why this suite exists: the shape deltas are written in the bone's local space and composed inside the
/// bone's rest frame, so a delta that is correct for one bone can be catastrophic for its children. The
/// shape of the bug is worth naming, because it is invisible to every test that came before: a
/// <i>world-space</i> scale written into that local slot does not survive being inherited. Each child
/// conjugates the pivot term by its own rest transform, and for a bone whose rest rotation is a half
/// turn - every vertical bone in a standing character - the pivot cancels entirely, leaving a scale
/// about the design-space origin. Nothing errors, the doll is still "scaled", and the arms land several
/// hundred units away from the body.
/// </para>
/// <para>
/// The assertions are therefore geometric and blunt on purpose: at the default values the doll must be
/// exactly at its rest pose, and at any extreme no vertex may travel further than a shape slider could
/// plausibly move it. Both would have failed loudly on the buggy version.
/// </para>
/// </remarks>
[TestSuite]
[RequireGodotRuntime]
public class ShapePipelineTest
{
    private const string BodyPath = "res://Test/PaperDoll/Fixtures/Legacy/Assets/sample_doll.json";
    private const string ChibiPath = "res://Test/PaperDoll/Fixtures/Legacy/Assets/sample_doll_chibi.json";
    private const string WardrobePath = "res://Test/PaperDoll/Fixtures/Legacy/Assets/sample_wardrobe.json";

    /// <summary>
    /// How far one shape slider may move a vertex, in design units.
    /// </summary>
    /// <remarks>
    /// The doll is 1000x1400 and the widest slider spans 0.80..1.40, so an honest reshape moves a vertex
    /// by tens of units. The buggy version moved the arms by 565, 752 and 1015 units.
    /// </remarks>
    private const float MaxCredibleDisplacement = 300f;

    // ───────────────────────── fixtures ─────────────────────────

    /// <summary>Reads an example asset through the engine, or returns null when there is no example dir.</summary>
    private static string? Read(string path)
    {
        if (!FileAccess.FileExists(path))
        {
            return null;
        }

        using var handle = FileAccess.Open(path, FileAccess.ModeFlags.Read);
        return handle?.GetAsText();
    }

    /// <summary>Builds one of the shipped bodies with the shipped wardrobe, or null without the examples.</summary>
    private static BaseBody? LoadBody(string bodyPath)
    {
        var body = Read(bodyPath);
        var wardrobe = Read(WardrobePath);
        if (body is null || wardrobe is null)
        {
            return null;
        }

        var result = PaperDollAssets.LoadMany([body, wardrobe]);

        // The sample has to load clean: these cases measure shape behaviour, and a warning about the
        // asset would otherwise be reported here without anyone noticing.
        AssertThat(result.DescribeIssues()).IsEqual(string.Empty);
        return result.Body;
    }

    /// <summary>Applies a parameter set and solves the skeleton and every mesh.</summary>
    private static void Solve(BaseBody body)
    {
        body.BodyParams.Apply(body.Skeleton);
        body.Skeleton.Solve();
        foreach (var renderable in body.Renderables)
        {
            renderable.Mesh.Solve(body.Skeleton);
        }
    }

    /// <summary>Summed distance between every deformed vertex and its rest position.</summary>
    private static float TotalDisplacement(BaseBody body)
    {
        var total = 0f;
        foreach (var renderable in body.Renderables)
        {
            var rest = renderable.Mesh.Rest;
            var deformed = renderable.Mesh.Deformed;
            for (var i = 0; i < deformed.Length && i < rest.Length; i++)
            {
                total += deformed[i].DistanceTo(rest[i]);
            }
        }

        return total;
    }

    /// <summary>The largest distance any single vertex travelled from its rest position.</summary>
    private static float WorstDisplacement(BaseBody body, out string renderableId)
    {
        var worst = 0f;
        renderableId = string.Empty;
        foreach (var renderable in body.Renderables)
        {
            var rest = renderable.Mesh.Rest;
            var deformed = renderable.Mesh.Deformed;
            for (var i = 0; i < deformed.Length && i < rest.Length; i++)
            {
                var distance = deformed[i].DistanceTo(rest[i]);
                if (distance > worst)
                {
                    worst = distance;
                    renderableId = renderable.Id;
                }
            }
        }

        return worst;
    }

    /// <summary>The deformed bounding box over every body part.</summary>
    private static (Vec2 Min, Vec2 Max) Bounds(BaseBody body)
    {
        var min = new Vec2(float.MaxValue, float.MaxValue);
        var max = new Vec2(float.MinValue, float.MinValue);
        foreach (var renderable in body.Renderables)
        {
            foreach (var point in renderable.Mesh.Deformed)
            {
                min = new Vec2(MathF.Min(min.X, point.X), MathF.Min(min.Y, point.Y));
                max = new Vec2(MathF.Max(max.X, point.X), MathF.Max(max.Y, point.Y));
            }
        }

        return (min, max);
    }

    /// <summary>Skips the case when the example assets are not part of this layout.</summary>
    private static bool NoExamples(BaseBody? body) => body is null;

    // ───────────────────────── the rest pose ─────────────────────────

    [TestCase]
    public void TheDefaultValuesLeaveTheDollExactlyAtItsRestPose()
    {
        foreach (var path in new[] { BodyPath, ChibiPath })
        {
            var body = LoadBody(path);
            if (NoExamples(body))
            {
                return;
            }

            Solve(body!);

            // A rule whose endpoints are not symmetric about 1 leaves the doll deformed the moment it
            // loads. That reads as "the rig is broken", not as "one endpoint is off by a hundredth",
            // which is why the loader now refuses it and this case pins the shipped assets down.
            //
            // The bound is per vertex, and only just above float noise: evaluating a scale at the middle
            // of its range rounds to within a millionth of 1, which over a 1400 unit figure is a few
            // thousandths of a unit. The defect this guards against moved vertices by hundreds.
            var worst = WorstDisplacement(body!, out var worstId);
            AssertThat(worst < 0.01f)
                .OverrideFailureMessage(
                    $"{path}: the doll is {worst:F4} units away from its rest pose at the default " +
                    $"parameter values (worst part '{worstId}')")
                .IsTrue();

            // Separately, and with no tolerance at all: a skeleton with no pose and no shape must solve
            // to exactly the identity. Asserting that here rather than through the shape path keeps the
            // two properties apart, because the shape path has a float floor (evaluating a scale at the
            // middle of its range is only accurate to about a millionth) while this one has none.
            body!.Skeleton.ResetPose();
            body.Skeleton.Solve();
            var invariant = body.Skeleton.RestInvariantError();
            // 1e-3 is float noise for this figure: a six-bone chain of translation-times-rotation
            // matrices accumulates about 1e-4 over coordinates near 1400. The defect this guards against
            // pushed it to 0.4, and an unnoticed one would read as a doll that is subtly the wrong shape.
            AssertThat(invariant < 1e-3f)
                .OverrideFailureMessage(
                    $"{path}: a skin matrix is {invariant:E2} away from the identity with no pose and no " +
                    "shape applied")
                .IsTrue();
        }
    }

    // ───────────────────────── the sliders ─────────────────────────

    [TestCase]
    public void NoParameterExtremeThrowsGeometryAcrossTheDesignSpace()
    {
        foreach (var path in new[] { BodyPath, ChibiPath })
        {
            var body = LoadBody(path);
            if (NoExamples(body))
            {
                return;
            }

            foreach (var definition in body!.BodyParams.Definitions)
            {
                foreach (var value in new[] { definition.Min, definition.Max })
                {
                    body.BodyParams.ResetToDefaults();
                    AssertThat(body.BodyParams.Set(definition.Name, value)).IsTrue();
                    Solve(body);

                    var worst = WorstDisplacement(body, out var worstId);
                    AssertThat(worst < MaxCredibleDisplacement)
                        .OverrideFailureMessage(
                            $"{path}: '{definition.Name}' at {value} moved '{worstId}' by {worst:F1} units, " +
                            $"which is more than a shape slider can plausibly do (limit " +
                            $"{MaxCredibleDisplacement:F0}). A scale that does not survive being inherited " +
                            "lands on the design-space origin instead of on its bone.")
                        .IsTrue();

                    // And the doll stays a doll: a shape change may push a vertex outside the design
                    // space by a little, but never to the far side of it.
                    var (min, max) = Bounds(body);
                    AssertThat(min.X > -200f && max.X < 1200f && min.Y > -200f && max.Y < 1600f)
                        .OverrideFailureMessage(
                            $"{path}: '{definition.Name}' at {value} put the doll's bounds at " +
                            $"({min.X:F0},{min.Y:F0})..({max.X:F0},{max.Y:F0}), outside any plausible pose")
                        .IsTrue();
                }
            }
        }
    }

    [TestCase]
    public void AShapeParameterOnlyMovesThePartsItsBonesDrive()
    {
        // The sharpest statement of "the delta is local": widening the thighs must not touch the head.
        // Under the pivot bug every part moved, because the scale was anchored to the design-space
        // origin rather than to a bone.
        var body = LoadBody(BodyPath);
        if (NoExamples(body))
        {
            return;
        }

        body!.BodyParams.ResetToDefaults();
        AssertThat(body.BodyParams.Set("thighWidth", 1.30f)).IsTrue();
        Solve(body);

        var headRange = 0f;
        var legRange = 0f;
        foreach (var renderable in body.Renderables)
        {
            var rest = renderable.Mesh.Rest;
            var deformed = renderable.Mesh.Deformed;
            var worst = 0f;
            for (var i = 0; i < deformed.Length && i < rest.Length; i++)
            {
                worst = MathF.Max(worst, deformed[i].DistanceTo(rest[i]));
            }

            if (renderable.Id.StartsWith("head", StringComparison.Ordinal))
            {
                headRange = MathF.Max(headRange, worst);
            }

            if (renderable.Id.StartsWith("leg", StringComparison.Ordinal))
            {
                legRange = MathF.Max(legRange, worst);
            }
        }

        AssertThat(legRange > 1f)
            .OverrideFailureMessage($"widening the thighs moved no leg vertex (worst {legRange:F2})")
            .IsTrue();
        AssertThat(headRange < 0.01f)
            .OverrideFailureMessage($"widening the thighs moved a head vertex by {headRange:F2} units")
            .IsTrue();
    }

    [TestCase]
    public void HeightMakesTheDollTallerAndShorterAboutItsOwnFeet()
    {
        var body = LoadBody(BodyPath);
        if (NoExamples(body))
        {
            return;
        }

        body!.BodyParams.ResetToDefaults();
        Solve(body);
        var (restMin, restMax) = Bounds(body);
        var restHeight = restMax.Y - restMin.Y;

        AssertThat(body!.BodyParams.Set("height", 0.85f)).IsTrue();
        Solve(body);
        var (shortMin, shortMax) = Bounds(body);
        var shortHeight = shortMax.Y - shortMin.Y;

        AssertThat(body.BodyParams.Set("height", 1.15f)).IsTrue();
        Solve(body);
        var (tallMin, tallMax) = Bounds(body);
        var tallHeight = tallMax.Y - tallMin.Y;

        AssertThat(shortHeight < restHeight - 20f)
            .OverrideFailureMessage($"height 0.85 gave a {shortHeight:F0} tall doll, rest is {restHeight:F0}")
            .IsTrue();
        AssertThat(tallHeight > restHeight + 20f)
            .OverrideFailureMessage($"height 1.15 gave a {tallHeight:F0} tall doll, rest is {restHeight:F0}")
            .IsTrue();

        // The feet stay near the ground: the figure grows upwards from where it stands instead of
        // sliding through the floor, which is what makes the slider usable while authoring a character.
        AssertThat(MathF.Abs(tallMax.Y - restMax.Y) < 120f)
            .OverrideFailureMessage(
                $"height 1.15 moved the bottom of the doll from {restMax.Y:F0} to {tallMax.Y:F0}")
            .IsTrue();
        AssertThat(tallMin.Y < shortMin.Y - 40f)
            .OverrideFailureMessage("height 1.15 did not move the top of the doll above the 0.85 pose")
            .IsTrue();
    }

    // ───────────────────────── the validator ─────────────────────────

    [TestCase]
    public void ARuleThatDoesNotRestoreTheRestPoseAtItsDefaultIsRefused()
    {
        // The mistake this catches was in the shipped sample: leg rules with endpoints 0.90 and 1.12,
        // which evaluate to 1.01 at the default 1.0 - a doll that is 1% taller than its own rest pose
        // before anything is touched, and a "reset" that does not return it there.
        const string json = """
        {
          "formatVersion": 1,
          "name": "OffByAHundredth",
          "body": {
            "designWidth": 1000,
            "designHeight": 1400,
            "bones": [{ "name": "hips", "parent": null, "head": [500, 1180], "tail": [500, 1000], "deformer": true }],
            "bodyParams": [{ "name": "height", "min": 0.85, "max": 1.15, "default": 1.0 }],
            "bodyParamRules": [
              { "param": "height", "bone": "hips", "kind": "scaleY", "atMin": 0.90, "atMax": 1.12 }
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

        AssertThat(ContainsCode(result.Issues, "param-default-not-identity")).IsTrue();
        AssertThat(result.Succeeded).IsFalse();
    }

    [TestCase]
    public void ASymmetricRuleIsAccepted()
    {
        // The counterpart: the same rule with endpoints symmetric about 1 is exactly the rest pose at the
        // default, so it must not be reported.
        const string json = """
        {
          "formatVersion": 1,
          "name": "Symmetric",
          "body": {
            "designWidth": 1000,
            "designHeight": 1400,
            "bones": [{ "name": "hips", "parent": null, "head": [500, 1180], "tail": [500, 1000], "deformer": true }],
            "bodyParams": [{ "name": "height", "min": 0.85, "max": 1.15, "default": 1.0 }],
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

        AssertThat(ContainsCode(result.Issues, "param-default-not-identity")).IsFalse();
        AssertThat(result.Succeeded).IsTrue();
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
}
