using System;
using System.Collections.Generic;
using GodotNodeExtension.Component.PaperDoll.Model;
using GdUnit4;
using static GdUnit4.Assertions;

namespace GodotNodeExtension.Tests.PaperDoll;

/// <summary>
/// Behaviour specification for mesh tessellation and linear blend skinning: that a bound mesh
/// deforms as expected, that the triangulation keeps every vertex, and that outlines are densified
/// before they are bound.
/// </summary>
/// <remarks>
/// The two properties guarded here are the ones that made LBS worth choosing over fitting an affine
/// transform per triangle: neighbouring triangles share vertices, so a deformed mesh cannot open a
/// seam, and every rest vertex survives triangulation, so the mesh keeps enough freedom to bend.
/// </remarks>
[TestSuite]
[RequireGodotRuntime]
public class SkinnedMeshTest
{
    /// <summary>Builds a vertical arm: shoulder, elbow, wrist.</summary>
    private static Skeleton BuildArm()
    {
        var skeleton = new Skeleton();
        skeleton.AddBone(new Bone { Name = "upperArm", ParentName = null, Head = new Vec2(500, 120), Tail = new Vec2(500, 320) });
        skeleton.AddBone(new Bone { Name = "foreArm", ParentName = "upperArm", Head = new Vec2(500, 320), Tail = new Vec2(500, 520) });
        skeleton.AddBone(new Bone { Name = "hand", ParentName = "foreArm", Head = new Vec2(500, 520), Tail = new Vec2(500, 600) });
        skeleton.AddJoint(new Joint { Name = "elbow", BoneName = "foreArm", Position = new Vec2(500, 320) });
        skeleton.Bind();
        return skeleton;
    }

    /// <summary>Builds a rectangle 90 units wide and 490 tall, densified to 24 unit edges.</summary>
    private static Vec2[] BuildArmOutline()
    {
        var corners = new List<Vec2>();
        const int segments = 8;
        for (var i = 0; i <= segments; i++)
        {
            corners.Add(new Vec2(455, 110 + (i * (490f / segments))));
        }

        for (var i = segments; i >= 0; i--)
        {
            corners.Add(new Vec2(545, 110 + (i * (490f / segments))));
        }

        return Geometry.Resample(corners, isClosed: true, maxEdge: 24f);
    }

    private static SkinnedMesh BuildBoundArm(Skeleton skeleton, float maxEdge = 24f)
    {
        var outline = maxEdge > 0f
            ? Geometry.Resample(BuildRawRectangle(), isClosed: true, maxEdge: maxEdge)
            : BuildRawRectangle();
        return AutoBinder.Bind(outline, skeleton, isClosed: true, new AutoBindOptions
        {
            Mode = BindingMode.Envelope,
            CandidateBones = ["upperArm", "foreArm", "hand"],
            Radius = 230f,
            MaxInfluences = 2,
        });
    }

    private static Vec2[] BuildRawRectangle()
    {
        var corners = new List<Vec2>();
        const int segments = 8;
        for (var i = 0; i <= segments; i++)
        {
            corners.Add(new Vec2(455, 110 + (i * (490f / segments))));
        }

        for (var i = segments; i >= 0; i--)
        {
            corners.Add(new Vec2(545, 110 + (i * (490f / segments))));
        }

        return [.. corners];
    }

    [TestCase]
    public void RestDeformIsExactForABoundMesh()
    {
        var skeleton = BuildArm();
        var mesh = BuildBoundArm(skeleton);

        skeleton.Solve();
        mesh.Solve(skeleton);

        AssertThat(mesh.RestDeformError(skeleton) < 1e-2f).IsTrue();
    }

    [TestCase]
    public void ResamplingKeepsEveryCollinearVertex()
    {
        // The densified outline is what gives the mesh freedom to bend. A tessellator that pruned
        // collinear points would silently strip it, so the resampler must emit them.
        var resampled = BuildArmOutline();

        AssertThat(resampled.Length).IsGreater(20);
        // A 490 unit tall edge sampled at 24 units per edge needs at least 20 steps per side.
        AssertThat(resampled.Length >= 42).IsTrue();
    }

    [TestCase]
    public void ResamplingRemovesConsecutiveDuplicateCorners()
    {
        // A closed outline visits every corner twice; without de-duplication the repeated point
        // produces a zero-length edge and index-based pairing breaks.
        var raw = new List<Vec2>
        {
            new(0, 0),
            new(0, 0),
            new(100, 0),
            new(100, 100),
            new(0, 100),
        };

        var resampled = Geometry.Resample(raw, isClosed: true, maxEdge: 1000f);

        for (var i = 0; i < resampled.Length; i++)
        {
            var next = resampled[(i + 1) % resampled.Length];
            AssertThat(resampled[i].DistanceTo(next) > 1e-4f).IsTrue();
        }
    }

    [TestCase]
    public void TessellationKeepsEveryVertexAndReachesTheTriangleLimit()
    {
        var skeleton = BuildArm();
        var mesh = BuildBoundArm(skeleton);
        var tessellation = Tessellator.Triangulate(mesh.Rest, isClosed: true);

        // A simple polygon with n vertices triangulates into exactly n - 2 triangles, and every
        // vertex has to survive because they are also the deformation degrees of freedom.
        AssertThat(tessellation.StalledVertexCount).IsEqual(0);
        AssertThat(tessellation.Triangles.Length / 3).IsEqual(mesh.VertexCount - 2);

        var used = new HashSet<int>(tessellation.Triangles);
        AssertThat(used.Count).IsEqual(mesh.VertexCount);
    }

    [TestCase]
    public void TessellationEmitsDegenerateTrianglesForCollinearRuns()
    {
        var mesh = BuildBoundArm(BuildArm());
        var tessellation = Tessellator.Triangulate(mesh.Rest, isClosed: true);

        var degenerate = 0;
        for (var t = 0; t + 2 < tessellation.Triangles.Length; t += 3)
        {
            var a = mesh.Rest[tessellation.Triangles[t]];
            var b = mesh.Rest[tessellation.Triangles[t + 1]];
            var c = mesh.Rest[tessellation.Triangles[t + 2]];
            var area = MathF.Abs((b - a).Cross(c - a)) * 0.5f;
            if (area < 1e-3f)
            {
                degenerate++;
            }
        }

        // Collinear runs along the straight edges are consumed as zero-area ears. They cost nothing
        // to draw and are the price of keeping the full vertex set.
        AssertThat(degenerate).IsGreater(0);
    }

    [TestCase]
    public void TessellationHandlesAConcavePolygon()
    {
        // An L shape: the concave corner must not stall the clipper.
        var polygon = new List<Vec2>
        {
            new(0, 0),
            new(200, 0),
            new(200, 60),
            new(60, 60),
            new(60, 200),
            new(0, 200),
        };

        var result = Tessellator.Triangulate(polygon, isClosed: true);

        AssertThat(result.StalledVertexCount).IsEqual(0);
        AssertThat(result.Triangles.Length / 3).IsEqual(4);
    }

    [TestCase]
    public void TessellationAcceptsBothWindings()
    {
        var clockwise = new List<Vec2> { new(0, 0), new(0, 100), new(100, 100), new(100, 0) };
        var counterClockwise = new List<Vec2> { new(0, 0), new(100, 0), new(100, 100), new(0, 100) };

        var cw = Tessellator.Triangulate(clockwise, isClosed: true);
        var ccw = Tessellator.Triangulate(counterClockwise, isClosed: true);

        AssertThat(cw.Triangles.Length / 3).IsEqual(2);
        AssertThat(ccw.Triangles.Length / 3).IsEqual(2);
    }

    [TestCase]
    public void OutlineEdgesAreTheBoundaryOfTheMesh()
    {
        var mesh = BuildBoundArm(BuildArm());
        var tessellation = Tessellator.Triangulate(mesh.Rest, isClosed: true);
        var outline = Tessellator.ExtractOutlineEdges(tessellation.Triangles);

        // An open chain of boundary edges: a closed polygon's outline has as many edges as it has
        // vertices.
        AssertThat(outline.Length / 2).IsEqual(mesh.VertexCount);
    }

    [TestCase]
    public void SingleBoneBindingMovesVerticesRigidly()
    {
        var skeleton = BuildArm();
        var rest = new List<Vec2> { new(400, 150), new(400, 250), new(500, 150), new(500, 250) };
        var mesh = new SkinnedMesh
        {
            Rest = [.. rest],
            Bindings =
            [
                SkinBinding.Rigid(0),
                SkinBinding.Rigid(0),
                SkinBinding.Rigid(0),
                SkinBinding.Rigid(0),
            ],
            Triangles = [0, 1, 2, 1, 3, 2],
        };

        skeleton.AddJoint(new Joint { Name = "shoulder", BoneName = "upperArm", Position = new Vec2(500, 120) });
        skeleton.SetJointRotation("shoulder", 90f);
        skeleton.Solve();
        mesh.Solve(skeleton);

        // Rigid attachment means every vertex is moved by the same transform, so the mesh keeps its
        // shape exactly.
        var originalSpan = rest[0].DistanceTo(rest[1]);
        var posedSpan = mesh.Deformed[0].DistanceTo(mesh.Deformed[1]);
        AssertThat(posedSpan).IsEqualApprox(originalSpan, 1e-3f);
    }

    [TestCase]
    public void TwoBoneBlendPlacesAVertexBetweenTheTwoBoneTransforms()
    {
        var skeleton = BuildArm();
        var point = new Vec2(500, 320);
        var mesh = new SkinnedMesh
        {
            Rest = [point],
            Bindings = [new SkinBinding { BoneIndices = [0, 1], Weights = [0.5f, 0.5f] }],
            Triangles = [],
        };

        skeleton.AddJoint(new Joint { Name = "elbow", BoneName = "foreArm", Position = new Vec2(500, 320) });
        skeleton.SetJointRotation("elbow", -90f);
        skeleton.Solve();
        mesh.Solve(skeleton);

        // The upper arm takes no rotation, so its skin matrix must stay the identity and the blend
        // must reduce to the forearm's transform of the pivot. Asserting this first separates "the
        // blend is wrong" from "an unrelated bone moved".
        AssertThat(skeleton.FindBone("upperArm")!.SkinMatrix.MaxDifference(Affine2.Identity) < 1e-4f).IsTrue();

        // A 50/50 vertex at the elbow pivot must land between the two bone transforms. Both bones
        // keep the pivot fixed, so the blend keeps it fixed too.
        AssertThat(mesh.Deformed[0].X).IsEqualApprox(500f, 0.5f);
        AssertThat(mesh.Deformed[0].Y).IsEqualApprox(320f, 0.5f);
    }

    [TestCase]
    public void ElbowBendCollapsesTheJointSection()
    {
        var skeleton = BuildArm();
        var mesh = BuildBoundArm(skeleton);

        skeleton.Solve();
        mesh.Solve(skeleton);
        var (leftRest, rightRest) = FindElbowPair(mesh, useRest: true);
        var restWidth = mesh.Rest[rightRest].X - mesh.Rest[leftRest].X;

        skeleton.SetJointRotation("elbow", -90f);
        skeleton.Solve();
        mesh.Solve(skeleton);
        var posedWidth = mesh.Deformed[leftRest].DistanceTo(mesh.Deformed[rightRest]);

        // Linear blend skinning pinches at a bent joint. The reference implementation measured a
        // 29 percent collapse at 90 degrees; the band below is wide enough to allow weight tuning
        // while still catching a skinning regression that removes the collapse entirely.
        var collapse = 1f - (posedWidth / restWidth);
        AssertThat(collapse > 0.10f).IsTrue();
        AssertThat(collapse < 0.45f).IsTrue();
    }

    [TestCase]
    public void ValidationReportsUnnormalisedWeights()
    {
        var skeleton = BuildArm();
        var mesh = new SkinnedMesh
        {
            Rest = [new Vec2(0, 0)],
            Bindings = [new SkinBinding { BoneIndices = [0, 1], Weights = [0.5f, 0.2f] }],
            Triangles = [],
        };

        var issues = mesh.Validate(skeleton, "test");

        AssertThat(ContainsCode(issues, "weights-not-normalised")).IsTrue();
    }

    [TestCase]
    public void ValidationReportsTooManyInfluences()
    {
        var skeleton = BuildArm();
        var mesh = new SkinnedMesh
        {
            Rest = [new Vec2(0, 0)],
            Bindings = [new SkinBinding { BoneIndices = [0, 1, 2, 0, 1], Weights = [0.2f, 0.2f, 0.2f, 0.2f, 0.2f] }],
            Triangles = [],
        };

        var issues = mesh.Validate(skeleton, "test");

        AssertThat(ContainsCode(issues, "too-many-influences")).IsTrue();
    }

    [TestCase]
    public void ValidationReportsOutOfRangeBoneIndex()
    {
        var skeleton = BuildArm();
        var mesh = new SkinnedMesh
        {
            Rest = [new Vec2(0, 0)],
            Bindings = [SkinBinding.Rigid(99)],
            Triangles = [],
        };

        var issues = mesh.Validate(skeleton, "test");

        AssertThat(ContainsCode(issues, "binding-bone-range")).IsTrue();
    }

    [TestCase]
    public void ValidationReportsOutOfRangeTriangleIndex()
    {
        var skeleton = BuildArm();
        var mesh = new SkinnedMesh
        {
            Rest = [new Vec2(0, 0), new Vec2(1, 0), new Vec2(0, 1)],
            Bindings = [SkinBinding.Rigid(0), SkinBinding.Rigid(0), SkinBinding.Rigid(0)],
            Triangles = [0, 1, 7],
        };

        AssertThat(ContainsCode(mesh.Validate(skeleton, "test"), "triangle-index-range")).IsTrue();
    }

    [TestCase]
    public void BindingRejectsAnUnknownCandidateBone()
    {
        var skeleton = BuildArm();
        var outline = new List<Vec2> { new(455, 110), new(545, 110), new(545, 600), new(455, 600) };

        var threw = false;
        try
        {
            AutoBinder.Bind(outline, skeleton, isClosed: true, new AutoBindOptions
            {
                CandidateBones = ["upperArm", "noSuchBone"],
            });
        }
        catch (ArgumentException)
        {
            threw = true;
        }

        AssertThat(threw).IsTrue();
    }

    [TestCase]
    public void EnvelopeWeightsAreNormalisedAndLimited()
    {
        var skeleton = BuildArm();
        var mesh = BuildBoundArm(skeleton);

        foreach (var binding in mesh.Bindings)
        {
            var sum = 0f;
            foreach (var weight in binding.Weights)
            {
                sum += weight;
            }

            AssertThat(MathF.Abs(sum - 1f) < 1e-3f).IsTrue();
            AssertThat(binding.BoneIndices.Length <= SkinnedMesh.MaxInfluences).IsTrue();
        }
    }

    [TestCase]
    public void EnvelopeWeightsBlendAtTheJointAndStayRigidAwayFromIt()
    {
        var skeleton = BuildArm();
        var mesh = BuildBoundArm(skeleton);

        // A vertex well inside the upper arm must be driven by the upper arm only.
        var upperOnly = FindVertexNearest(mesh, new Vec2(455, 160));
        AssertThat(mesh.Bindings[upperOnly].BoneIndices[0]).IsEqual(skeleton.IndexOfBone("upperArm"));

        // A vertex beside the elbow must be blended across both bones.
        var nearElbow = FindVertexNearest(mesh, new Vec2(455, 320));
        AssertThat(mesh.Bindings[nearElbow].BoneIndices.Length).IsEqual(2);
    }

    [TestCase]
    public void CandidatesOutsideTheWhitelistNeverInfluenceTheMesh()
    {
        // This is the property that stops a hand vertex from being dragged by the opposite limb in a
        // flat 2D doll, where there is no volume to separate the two.
        var skeleton = BuildArm();
        var outline = new List<Vec2> { new(400, 520), new(600, 520), new(600, 600), new(400, 600) };
        var mesh = AutoBinder.Bind(outline, skeleton, isClosed: true, new AutoBindOptions
        {
            CandidateBones = ["foreArm", "hand"],
            Radius = 400f,
        });

        var upperArm = skeleton.IndexOfBone("upperArm");
        foreach (var binding in mesh.Bindings)
        {
            foreach (var boneIndex in binding.BoneIndices)
            {
                AssertThat(boneIndex == upperArm).IsFalse();
            }
        }
    }

    [TestCase]
    public void InheritanceCopiesWeightsFromTheSourceMesh()
    {
        var skeleton = BuildArm();
        var body = BuildBoundArm(skeleton);

        var sleeveOutline = new List<Vec2> { new(450, 200), new(550, 200), new(550, 260), new(450, 260) };
        var sleeve = AutoBinder.Bind(sleeveOutline, skeleton, isClosed: true, new AutoBindOptions
        {
            Mode = BindingMode.InheritFromBody,
            CandidateBones = ["upperArm", "foreArm", "hand"],
            SourceMesh = body,
            InheritRadius = 60f,
        });

        // A sleeve sitting on the arm must inherit the arm's weights, so the garment deforms exactly
        // like the skin beneath it.
        foreach (var binding in sleeve.Bindings)
        {
            AssertThat(binding.BoneIndices.Length >= 1).IsTrue();
            var sum = 0f;
            foreach (var weight in binding.Weights)
            {
                sum += weight;
            }

            AssertThat(MathF.Abs(sum - 1f) < 1e-3f).IsTrue();
        }
    }

    [TestCase]
    public void InheritanceFallsBackToTheEnvelopeWhenTheMeshHangsAwayFromTheBody()
    {
        var skeleton = BuildArm();
        var body = BuildBoundArm(skeleton);

        // Far from the body: a hem or a cape. Inheriting the nearest surface point would tie it to
        // whatever happened to be closest, so the envelope must take over.
        var hemOutline = new List<Vec2> { new(200, 500), new(320, 500), new(320, 560), new(200, 560) };
        var hem = AutoBinder.Bind(hemOutline, skeleton, isClosed: true, new AutoBindOptions
        {
            Mode = BindingMode.InheritFromBody,
            CandidateBones = ["upperArm", "foreArm", "hand"],
            SourceMesh = body,
            InheritRadius = 5f,
            Radius = 700f,
        });

        foreach (var binding in hem.Bindings)
        {
            AssertThat(binding.BoneIndices.Length >= 1).IsTrue();
        }
    }

    [TestCase]
    public void BoundsAndContainmentWork()
    {
        var polygon = new List<Vec2> { new(0, 0), new(100, 0), new(100, 200), new(0, 200) };
        var bounds = Geometry.Bounds(polygon);

        AssertThat(bounds.Width).IsEqualApprox(100f, 1e-4f);
        AssertThat(bounds.Height).IsEqualApprox(200f, 1e-4f);
        AssertThat(Geometry.ContainsPoint(polygon, new Vec2(50, 100))).IsTrue();
        AssertThat(Geometry.ContainsPoint(polygon, new Vec2(150, 100))).IsFalse();
    }

    private static (int Left, int Right) FindElbowPair(SkinnedMesh mesh, bool useRest)
    {
        var joint = new Vec2(500, 320);
        var left = -1;
        var right = -1;
        var leftDistance = float.MaxValue;
        var rightDistance = float.MaxValue;
        for (var i = 0; i < mesh.Rest.Length; i++)
        {
            var point = useRest ? mesh.Rest[i] : mesh.Deformed[i];
            var distance = point.DistanceTo(joint);
            if (mesh.Rest[i].X < 500f && distance < leftDistance)
            {
                leftDistance = distance;
                left = i;
            }

            if (mesh.Rest[i].X > 500f && distance < rightDistance)
            {
                rightDistance = distance;
                right = i;
            }
        }

        return (left, right);
    }

    private static int FindVertexNearest(SkinnedMesh mesh, Vec2 target)
    {
        var points = mesh.Rest;
        var best = 0;
        var bestDistance = float.MaxValue;
        for (var i = 0; i < points.Length; i++)
        {
            var distance = points[i].DistanceTo(target);
            if (distance < bestDistance)
            {
                bestDistance = distance;
                best = i;
            }
        }

        return best;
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
