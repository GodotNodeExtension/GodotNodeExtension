using System;
using System.Collections.Generic;
using GodotNodeExtension.Component.PaperDoll.Model;
using GdUnit4;
using static GdUnit4.Assertions;

namespace GodotNodeExtension.Tests.PaperDoll;

/// <summary>
/// Behaviour specification for the doll skeleton: bind-pose construction, pose composition and the
/// rest-pose invariant.
/// </summary>
/// <remarks>
/// <para>
/// The rest-pose invariant is the reason this suite exists. While developing the reference
/// implementation, four separate composition mistakes each displaced the entire rest pose while
/// every animated pose still looked plausible; only an explicit invariant check found them. The
/// counterexample tests below pin those mistakes down so the same regression cannot return silently.
/// </para>
/// <para>
/// The model layer itself needs no Godot runtime, but the suite still carries
/// <c>[RequireGodotRuntime]</c> because every discovered test suite in this repository does; the
/// gdUnit analyzer (GdUnit0501) requires it.
/// </para>
/// </remarks>
[TestSuite]
[RequireGodotRuntime]
public class SkeletonTest
{
    /// <summary>Builds a three-bone vertical chain: shoulder, elbow, wrist.</summary>
    private static Skeleton BuildArm()
    {
        var skeleton = new Skeleton();
        skeleton.AddBone(new Bone { Name = "upperArm", ParentName = null, Head = new Vec2(500, 120), Tail = new Vec2(500, 320) });
        skeleton.AddBone(new Bone { Name = "foreArm", ParentName = "upperArm", Head = new Vec2(500, 320), Tail = new Vec2(500, 520) });
        skeleton.AddBone(new Bone { Name = "hand", ParentName = "foreArm", Head = new Vec2(500, 520), Tail = new Vec2(500, 600) });
        skeleton.Bind();
        return skeleton;
    }

    [TestCase]
    public void BindResolvesParentsAndKeepsRigidRestTransforms()
    {
        var skeleton = BuildArm();

        AssertThat(skeleton.Bones.Count).IsEqual(3);
        AssertThat(skeleton.IndexOfBone("foreArm")).IsEqual(1);
        AssertThat(skeleton.Bones[1].ParentIndex).IsEqual(0);
        AssertThat(skeleton.Bones[2].ParentIndex).IsEqual(1);
        AssertThat(skeleton.Bones[0].ParentIndex).IsEqual(-1);

        // A rigid bind pose has no scale, so the local x axis stays unit length.
        var rest = skeleton.Bones[0].RestWorld;
        var unitX = rest.TransformVector(new Vec2(1, 0));
        AssertThat(unitX.Length).IsEqualApprox(1f, 1e-4f);
    }

    [TestCase]
    public void RestWorldMapsLocalUnitToBoneEnds()
    {
        var skeleton = BuildArm();
        var bone = skeleton.Bones[1];

        var head = bone.RestWorld.Transform(Vec2.Zero);
        var tail = bone.RestWorld.Transform(new Vec2(0, 1));

        AssertThat(head.X).IsEqualApprox(500f, 1e-3f);
        AssertThat(head.Y).IsEqualApprox(320f, 1e-3f);
        // The bone is 200 units long along +y in world space, so a local unit step lands on the tail.
        AssertThat(tail.X).IsEqualApprox(500f, 1e-3f);
        AssertThat(tail.Y).IsEqualApprox(321f, 1e-3f);
    }

    [TestCase]
    public void RestPosePlacesEveryBoneAtItsAuthoredPosition()
    {
        var skeleton = BuildArm();
        skeleton.Solve();

        // RestWorld is measured from the world origin, so the pose at rest must reproduce the head
        // of every bone exactly. A composition that folds in a parent-relative offset double-counts
        // the parent and displaces the chain, which this pins down.
        foreach (var bone in skeleton.Bones)
        {
            var posedHead = bone.PoseWorld.Transform(Vec2.Zero);
            AssertThat(posedHead.X).IsEqualApprox(bone.Head.X, 0.5f);
            AssertThat(posedHead.Y).IsEqualApprox(bone.Head.Y, 0.5f);
        }
    }

    [TestCase]
    public void SkinMatrixIsIdentityAtRestForEveryBone()
    {
        var skeleton = BuildArm();

        AssertThat(skeleton.RestInvariantError() < 1e-4f).IsTrue();

        foreach (var bone in skeleton.Bones)
        {
            AssertThat(bone.SkinMatrix.IsIdentity(1e-4f)).IsTrue();
        }
    }

    [TestCase]
    public void RestInvariantIsExactEvenAfterPosingAndResetting()
    {
        var skeleton = BuildArm();
        skeleton.AddJoint(new Joint { Name = "elbow", BoneName = "foreArm", Position = new Vec2(500, 320) });

        // SetJointRotation only stores the local pose; Solve is what pushes it into the skin
        // matrices, which keeps a multi-joint update to a single solve per frame.
        AssertThat(skeleton.SetJointRotation("elbow", -90f)).IsTrue();
        skeleton.Solve();
        AssertThat(skeleton.FindBone("foreArm")!.SkinMatrix.IsIdentity()).IsFalse();

        skeleton.ResetPose();
        AssertThat(skeleton.RestInvariantError() < 1e-4f).IsTrue();
    }

    [TestCase]
    public void RotationRequestForAJointThatWasNeverRegisteredIsRefused()
    {
        // Guards the trap this suite fell into first: a joint that is not registered makes the
        // rotation a silent no-op, which looks exactly like a composition bug.
        var skeleton = BuildArm();

        AssertThat(skeleton.SetJointRotation("elbow", -90f)).IsFalse();
        skeleton.Solve();
        AssertThat(skeleton.RestInvariantError() < 1e-4f).IsTrue();
    }

    [TestCase]
    public void RotatingAJointKeepsTheJointPivotFixed()
    {
        var skeleton = BuildArm();
        var joint = new Joint { Name = "elbow", BoneName = "foreArm", Position = new Vec2(500, 320) };
        skeleton.AddJoint(joint);

        skeleton.SetJointRotation("elbow", -90f);
        skeleton.Solve();

        var bone = skeleton.FindBone("foreArm")!;

        // A joint's visible position is its skinned position: SkinMatrix maps rest world space to
        // posed world space. PoseWorld alone is the bone's own frame and does not describe where a
        // rest-space point ends up — using it here is what made this test fail while the model was
        // already correct.
        var posedPivot = bone.SkinMatrix.Transform(joint.Position);

        // A rotation about the joint must not move the joint itself.
        AssertThat(posedPivot.X).IsEqualApprox(500f, 1e-2f);
        AssertThat(posedPivot.Y).IsEqualApprox(320f, 1e-2f);
    }

    [TestCase]
    public void RotatingTheElbowMovesTheWristAlongTheRotatedBone()
    {
        var skeleton = BuildArm();
        skeleton.AddJoint(new Joint { Name = "elbow", BoneName = "foreArm", Position = new Vec2(500, 320) });
        var wrist = new Vec2(500, 520);

        skeleton.SetJointRotation("elbow", -90f);
        skeleton.Solve();

        var foreArm = skeleton.FindBone("foreArm")!;
        var posedWrist = foreArm.SkinMatrix.Transform(wrist);

        // A -90 degree turn in a y-down space swings the wrist from below the elbow to its right.
        AssertThat(posedWrist.X - 500f).IsEqualApprox(200f, 0.5f);
        AssertThat(posedWrist.Y - 320f).IsEqualApprox(0f, 0.5f);
    }

    [TestCase]
    public void HingeJointClampsRotationToItsLimits()
    {
        var skeleton = BuildArm();
        skeleton.AddJoint(new Joint
        {
            Name = "elbow",
            BoneName = "foreArm",
            Position = new Vec2(500, 320),
            Dof = JointDof.Hinge,
            MinDegrees = 0f,
            MaxDegrees = 90f,
        });

        AssertThat(skeleton.SetJointRotation("elbow", -45f)).IsTrue();
        // Clamped to the minimum, so the wrist stays below the elbow.
        skeleton.Solve();
        var foreArm = skeleton.FindBone("foreArm")!;
        var wrist = foreArm.PoseWorld.Transform(foreArm.RestWorldInv.Transform(new Vec2(500, 520)));
        AssertThat(wrist.X).IsEqualApprox(500f, 0.5f);
        AssertThat(wrist.Y).IsEqualApprox(520f, 0.5f);
    }

    [TestCase]
    public void FixedJointIgnoresRotationRequests()
    {
        var skeleton = BuildArm();
        skeleton.AddJoint(new Joint
        {
            Name = "wrist",
            BoneName = "hand",
            Position = new Vec2(500, 520),
            Dof = JointDof.Fixed,
        });

        skeleton.SetJointRotation("wrist", 45f);
        skeleton.Solve();

        AssertThat(skeleton.FindBone("hand")!.SkinMatrix.IsIdentity()).IsTrue();
    }

    [TestCase]
    public void UnknownJointNameIsReportedRatherThanThrowing()
    {
        var skeleton = BuildArm();

        AssertThat(skeleton.SetJointRotation("doesNotExist", 30f)).IsFalse();
    }

    [TestCase]
    public void BindOrdersBonesSoParentsPrecedeChildren()
    {
        // Declared deliberately out of order.
        var skeleton = new Skeleton();
        skeleton.AddBone(new Bone { Name = "hand", ParentName = "foreArm", Head = new Vec2(500, 520), Tail = new Vec2(500, 600) });
        skeleton.AddBone(new Bone { Name = "foreArm", ParentName = "upperArm", Head = new Vec2(500, 320), Tail = new Vec2(500, 520) });
        skeleton.AddBone(new Bone { Name = "upperArm", ParentName = null, Head = new Vec2(500, 120), Tail = new Vec2(500, 320) });
        skeleton.Bind();

        AssertThat(skeleton.IndexOfBone("upperArm")).IsEqual(0);
        AssertThat(skeleton.IndexOfBone("foreArm")).IsEqual(1);
        AssertThat(skeleton.IndexOfBone("hand")).IsEqual(2);
        AssertThat(skeleton.RestInvariantError() < 1e-4f).IsTrue();
    }

    [TestCase]
    public void ValidationAcceptsAWellFormedSkeleton()
    {
        var skeleton = BuildArm();
        skeleton.AddJoint(new Joint { Name = "elbow", BoneName = "foreArm", Position = new Vec2(500, 320) });

        AssertThat(skeleton.Validate().Count).IsEqual(0);
    }

    [TestCase]
    public void ValidationReportsDuplicateBoneNames()
    {
        var skeleton = new Skeleton();
        skeleton.AddBone(new Bone { Name = "arm", ParentName = null, Head = Vec2.Zero, Tail = new Vec2(0, 100) });
        skeleton.AddBone(new Bone { Name = "arm", ParentName = null, Head = Vec2.Zero, Tail = new Vec2(0, 100) });

        var issues = skeleton.Validate();

        AssertThat(ContainsCode(issues, "duplicate-bone")).IsTrue();
        AssertThat(ContainsCode(issues, "multiple-roots")).IsTrue();
    }

    [TestCase]
    public void ValidationReportsUnknownParentByName()
    {
        var skeleton = new Skeleton();
        skeleton.AddBone(new Bone { Name = "hand", ParentName = "missingForeArm", Head = Vec2.Zero, Tail = new Vec2(0, 100) });

        var issues = skeleton.Validate();

        AssertThat(ContainsCode(issues, "unknown-parent")).IsTrue();
        AssertThat(FindMessage(issues, "unknown-parent")).Contains("missingForeArm");
        AssertThat(FindMessage(issues, "unknown-parent")).Contains("hand");
    }

    [TestCase]
    public void ValidationReportsCycleInParentLinks()
    {
        var skeleton = new Skeleton();
        skeleton.AddBone(new Bone { Name = "a", ParentName = "b", Head = Vec2.Zero, Tail = new Vec2(0, 100) });
        skeleton.AddBone(new Bone { Name = "b", ParentName = "a", Head = Vec2.Zero, Tail = new Vec2(0, 100) });

        var issues = skeleton.Validate();

        AssertThat(ContainsCode(issues, "bone-cycle")).IsTrue();
    }

    [TestCase]
    public void ValidationReportsJointBoundToMissingBone()
    {
        var skeleton = BuildArm();
        skeleton.AddJoint(new Joint { Name = "ghost", BoneName = "noSuchBone", Position = Vec2.Zero });

        var issues = skeleton.Validate();

        AssertThat(ContainsCode(issues, "unknown-joint-bone")).IsTrue();
        AssertThat(FindMessage(issues, "unknown-joint-bone")).Contains("noSuchBone");
    }

    [TestCase]
    public void ValidationReportsDuplicateJointNames()
    {
        var skeleton = BuildArm();
        skeleton.AddJoint(new Joint { Name = "elbow", BoneName = "foreArm", Position = Vec2.Zero });
        skeleton.AddJoint(new Joint { Name = "elbow", BoneName = "foreArm", Position = Vec2.Zero });

        AssertThat(ContainsCode(skeleton.Validate(), "duplicate-joint")).IsTrue();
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
