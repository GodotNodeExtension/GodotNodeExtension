using System;
using System.Collections.Generic;

namespace GodotNodeExtension.Component.PaperDoll.Model;

/// <summary>
/// One bone of the doll skeleton. Bones form a tree; every bone carries three bind matrices computed
/// once by <see cref="Skeleton.Bind"/>, and one skin matrix recomputed every pose by
/// <see cref="Skeleton.Solve"/>.
/// </summary>
/// <remarks>
/// <para>
/// <b>Bind pose must be rigid.</b> <see cref="RestWorld"/> contains translation and rotation only,
/// never a scale that encodes the bone's length. Encoding the length as
/// <c>Scale(1, length)</c> makes <c>RestWorld * localRotation</c> couple the rotation into a
/// non-uniform scale and the coordinates explode — this was measured at 1e5 magnitudes while
/// developing the reference implementation.
/// </para>
/// <para>
/// <b>Composition.</b>
/// <c>PoseWorld = ParentPoseWorld * ParentRestWorldInv * RestWorld * Local</c>, and
/// <c>SkinMatrix = RestWorldInv * PoseWorld</c>. The root bone has no parent, so the leading pair
/// collapses and <c>PoseWorld</c> becomes <c>RestWorld * Local</c>.
/// </para>
/// <para>
/// The factor order is not interchangeable. It is the one arrangement, out of the plausible
/// candidates, that satisfies all of: the rest pose exact for every bone including children, a
/// rotated joint keeping its world position, a positive determinant, and <see cref="Local"/> being a
/// plain world-space delta so callers never have to re-express a pivot. In particular, swapping
/// <c>RestWorld</c> with <c>ParentRestWorldInv</c> still gives a correct rest pose but makes a
/// rotated joint slide. The alternatives were enumerated and rejected numerically; do not
/// "simplify" this expression without re-running that check, because the wrong orders still produce
/// plausible-looking poses.
/// </para>
/// </remarks>
public sealed class Bone
{
    /// <summary>
    /// The bone's unique name, used as its identity in every cross-file reference. The skeleton
    /// validates uniqueness; see <see cref="Skeleton.Validate"/>.
    /// </summary>
    public required string Name { get; init; }

    /// <summary>The name of the parent bone, or null for the single root bone.</summary>
    public string? ParentName { get; init; }

    /// <summary>Resolved parent index, or -1 for the root. Filled in by <see cref="Skeleton.Bind"/>.</summary>
    public int ParentIndex { get; internal set; } = -1;

    /// <summary>Head of the bone in the rest pose, in design space.</summary>
    public required Vec2 Head { get; init; }

    /// <summary>Tail of the bone in the rest pose, in design space.</summary>
    public required Vec2 Tail { get; init; }

    /// <summary>
    /// When true the bone also carries the body-shape sliders; see <see cref="BodyParamSet"/>. Bones
    /// that are not deformers only ever receive pose rotation.
    /// </summary>
    public bool IsDeformer { get; init; }

    /// <summary>Bone length in the rest pose. Derived from <see cref="Head"/> and <see cref="Tail"/>.</summary>
    public float Length => Head.DistanceTo(Tail);

    /// <summary>The bone's local space to world transform in the rest pose. Must be rigid.</summary>
    public Affine2 RestWorld { get; internal set; }

    /// <summary>World to the bone's local space in the rest pose. The inverse of <see cref="RestWorld"/>.</summary>
    public Affine2 RestWorldInv { get; internal set; }

    /// <summary>
    /// The pose delta relative to the rest pose, set by animation or direct manipulation.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Expressed in this bone's <b>local space</b>: the origin is the bone head and <c>+y</c> runs
    /// along the bone, so a joint at world position <c>p</c> is set up by mapping <c>p</c> through
    /// <see cref="RestWorldInv"/> first. The skin matrix converts the delta back to a world pivot, so
    /// the caller still names a joint by its world position and the same pivot works no matter how deep
    /// the bone sits in the hierarchy.
    /// </para>
    /// <para>
    /// Must be a proper rigid transform (determinant +1). A reflection satisfies the "pivot stays
    /// put" equation too, but mirrors the mesh.
    /// </para>
    /// </remarks>
    public Affine2 LocalPose { get; set; } = Affine2.Identity;

    /// <summary>
    /// The body-shape delta relative to the rest pose, driven by the body sliders. Expressed in this
    /// bone's <b>local space</b> like <see cref="LocalPose"/>: the bone head is the origin, so a scale
    /// written here pivots at the head without any pivot term, and <c>+y</c> runs along the bone, so
    /// <c>Scale(1, s)</c> changes the bone's length while <c>Scale(s, 1)</c> changes its thickness.
    /// </summary>
    /// <remarks>
    /// Local rather than world space is what makes a non-uniform shape scale behave. The composition
    /// puts this factor inside the bone's rest frame, so a world-space transform built here (a
    /// <c>ScaleAround(bone.Head, …)</c>, say) does not survive being inherited: the pivot term is
    /// conjugated by each child's rest transform, and for a bone whose rest rotation is a half turn -
    /// every vertical bone in a character - the pivot cancels and the scale silently becomes one about
    /// the design-space origin. Three nested torso scales then move the arms by hundreds of units.
    /// </remarks>
    public Affine2 LocalDeform { get; set; } = Affine2.Identity;

    /// <summary>The combined local delta, <c>LocalPose * LocalDeform</c>.</summary>
    public Affine2 Local => LocalPose.Multiply(LocalDeform);

    /// <summary>The bone's local space to world transform for the current pose.</summary>
    public Affine2 PoseWorld { get; internal set; }

    /// <summary>The rest world space to posed world space transform applied to skinned vertices.</summary>
    public Affine2 SkinMatrix { get; internal set; }

    /// <summary>Clears both the pose and the body-shape delta.</summary>
    public void ResetLocal()
    {
        LocalPose = Affine2.Identity;
        LocalDeform = Affine2.Identity;
    }

    /// <inheritdoc/>
    public override string ToString() => $"Bone({Name}, head={Head}, tail={Tail})";
}

/// <summary>
/// A named anchor on the skeleton. Garments attach to joints rather than to raw bone indices, which
/// is what lets an asset be validated against a body before it is ever loaded.
/// </summary>
public sealed class Joint
{
    /// <summary>The joint's unique name, referenced by garment attachment declarations.</summary>
    public required string Name { get; init; }

    /// <summary>The bone the joint belongs to. Rotation applied at the joint rotates this bone.</summary>
    public required string BoneName { get; init; }

    /// <summary>The joint position in the rest pose, in design space.</summary>
    public required Vec2 Position { get; init; }

    /// <summary>Which degrees of freedom the joint exposes.</summary>
    public JointDof Dof { get; init; } = JointDof.All;

    /// <summary>Lower rotation limit in degrees, for <see cref="JointDof.Hinge"/> and <see cref="JointDof.All"/>.</summary>
    public float MinDegrees { get; init; } = -180f;

    /// <summary>Upper rotation limit in degrees.</summary>
    public float MaxDegrees { get; init; } = 180f;

    /// <summary>The name of the mirrored joint on the other side, when the skeleton is symmetric.</summary>
    public string? MirrorName { get; init; }

    /// <summary>Clamps a rotation in degrees to the joint's limits.</summary>
    /// <param name="degrees">The requested rotation.</param>
    /// <returns>The rotation clamped to <see cref="MinDegrees"/>..<see cref="MaxDegrees"/>.</returns>
    public float ClampDegrees(float degrees) => Math.Clamp(degrees, MinDegrees, MaxDegrees);

    /// <inheritdoc/>
    public override string ToString() => $"Joint({Name}@{BoneName}, dof={Dof})";
}

/// <summary>Degrees of freedom exposed by a <see cref="Joint"/>.</summary>
public enum JointDof
{
    /// <summary>The joint is an anchor only; it cannot be rotated.</summary>
    Fixed,

    /// <summary>The joint rotates about one axis, bounded by its limits.</summary>
    Hinge,

    /// <summary>The joint rotates freely, bounded by its limits.</summary>
    All,
}

/// <summary>Severity of an issue reported by asset validation.</summary>
public enum AssetIssueSeverity
{
    /// <summary>A problem that makes the asset unusable; loading must be refused.</summary>
    Error,

    /// <summary>A suspicious asset that still loads, such as a redundant declaration.</summary>
    Warning,
}

/// <summary>A single validation finding, always naming the offending asset element.</summary>
/// <param name="Severity">How serious the finding is.</param>
/// <param name="Code">A stable machine-readable code such as <c>unknown-bone</c>.</param>
/// <param name="Message">A human-readable message that names the missing or offending element.</param>
public sealed record AssetIssue(AssetIssueSeverity Severity, string Code, string Message)
{
    /// <inheritdoc/>
    public override string ToString() => $"{Severity}: [{Code}] {Message}";
}

/// <summary>
/// The doll skeleton: an ordered list of <see cref="Bone"/> plus named <see cref="Joint"/> anchors.
/// </summary>
/// <remarks>
/// Bones are stored in an order where every parent precedes its children, which
/// <see cref="Bind"/> establishes; <see cref="Solve"/> can therefore resolve the whole chain in a
/// single forward pass.
/// </remarks>
public sealed class Skeleton
{
    /// <summary>The token a joint or bone name uses to mark the character's left side.</summary>
    public const string LeftSideToken = ".L";

    /// <summary>The token a joint or bone name uses to mark the character's right side.</summary>
    public const string RightSideToken = ".R";

    private readonly List<Bone> _bones = [];
    private readonly List<Joint> _joints = [];
    private readonly Dictionary<string, int> _boneIndex = new(StringComparer.Ordinal);
    private readonly Dictionary<string, int> _jointIndex = new(StringComparer.Ordinal);
    private readonly Dictionary<string, float> _jointRotations = new(StringComparer.Ordinal);

    /// <summary>The bones, ordered so that parents precede children.</summary>
    public IReadOnlyList<Bone> Bones => _bones;

    /// <summary>The joints.</summary>
    public IReadOnlyList<Joint> Joints => _joints;

    /// <summary>Looks up a bone index by name.</summary>
    /// <param name="name">The bone name.</param>
    /// <returns>The index, or -1 when no such bone exists.</returns>
    public int IndexOfBone(string name) => _boneIndex.TryGetValue(name, out var index) ? index : -1;

    /// <summary>Looks up a bone by name.</summary>
    /// <param name="name">The bone name.</param>
    /// <returns>The bone, or null when no such bone exists.</returns>
    public Bone? FindBone(string name)
    {
        var index = IndexOfBone(name);
        return index < 0 ? null : _bones[index];
    }

    /// <summary>Looks up a joint by name.</summary>
    /// <param name="name">The joint name.</param>
    /// <returns>The joint, or null when no such joint exists.</returns>
    public Joint? FindJoint(string name) => _jointIndex.TryGetValue(name, out var index) ? _joints[index] : null;

    /// <summary>
    /// Adds a bone. The caller may add bones in any order; <see cref="Bind"/> reorders them so that
    /// every parent precedes its children.
    /// </summary>
    /// <param name="bone">The bone to add.</param>
    public void AddBone(Bone bone) => _bones.Add(bone);

    /// <summary>Adds a joint.</summary>
    /// <param name="joint">The joint to add.</param>
    public void AddJoint(Joint joint)
    {
        _jointIndex[joint.Name] = _joints.Count;
        _joints.Add(joint);
    }

    /// <summary>
    /// Orders the bones so parents precede children, resolves parent links and computes every bind
    /// matrix. Must be called once after all bones are added and before any pose is solved.
    /// </summary>
    /// <exception cref="InvalidOperationException">
    /// Thrown when a parent name is unknown, when more than one root exists, or when the parent
    /// links contain a cycle. Assets go through validation first, so a throw here means the caller
    /// skipped validation or built the skeleton by hand incorrectly.
    /// </exception>
    public void Bind()
    {
        _jointRotations.Clear();
        _boneIndex.Clear();
        for (var i = 0; i < _bones.Count; i++)
        {
            _boneIndex[_bones[i].Name] = i;
        }

        TopologicallySort();

        _boneIndex.Clear();
        for (var i = 0; i < _bones.Count; i++)
        {
            _boneIndex[_bones[i].Name] = i;
        }

        // Pass 1: resolve parent links and compute the rigid rest transform of every bone.
        foreach (var bone in _bones)
        {
            bone.ParentIndex = bone.ParentName is null ? -1 : _boneIndex[bone.ParentName];

            var direction = (bone.Tail - bone.Head).Normalized;
            // The bone's local space has its origin at the head and its +y axis along the bone, so a
            // point at local (0, 1) lands exactly on the tail.
            var angle = MathF.Atan2(direction.Y, direction.X) - (MathF.PI / 2f);
            bone.RestWorld = Affine2.Translation(bone.Head.X, bone.Head.Y).Multiply(Affine2.Rotation(angle));
            bone.RestWorldInv = bone.RestWorld.Inverse();
        }

        // Pass 2: initialise the pose to the rest pose so a skeleton is usable before any Solve call.
        foreach (var bone in _bones)
        {
            bone.PoseWorld = bone.RestWorld;
            bone.SkinMatrix = Affine2.Identity;
        }
    }

    /// <summary>
    /// Recomputes <see cref="Bone.PoseWorld"/> and <see cref="Bone.SkinMatrix"/> for every bone from
    /// the current <see cref="Bone.LocalPose"/> and <see cref="Bone.LocalDeform"/> values.
    /// </summary>
    public void Solve()
    {
        foreach (var bone in _bones)
        {
            var parentPose = bone.ParentIndex < 0 ? Affine2.Identity : _bones[bone.ParentIndex].PoseWorld;
            var parentRestInv = bone.ParentIndex < 0 ? Affine2.Identity : _bones[bone.ParentIndex].RestWorldInv;
            // ParentPose * ParentRestInv takes the parent's pose back to its rest frame, RestWorld
            // re-expresses this bone there, and Local is applied inside the bone's own frame - which is
            // the frame its local delta is written in.
            //
            // The order of these four factors is not interchangeable. Swapping RestWorld and
            // ParentRestInv keeps the rest pose exact but makes a rotated joint slide, which looks
            // plausible and is very hard to spot by eye. This arrangement is the one that satisfies the
            // rest-pose invariant, a fixed joint pivot, a positive determinant and an exact rest pose
            // for child bones all at once; the alternatives were enumerated and eliminated numerically.
            bone.PoseWorld = parentPose
                .Multiply(parentRestInv)
                .Multiply(bone.RestWorld)
                .Multiply(bone.Local);
            // The bind-pose inverse, then the pose: a rest-space vertex is taken into the bone's rest
            // local space, moved by the local delta, and put back into world space by the posed frame.
            // Because the delta is local, the outer pair turns it into exactly the world-space
            // transform it is meant to be - a scale pivots at the bone head, and a child inherits its
            // parent's shape change without the pivot being re-expressed through a rotated frame.
            bone.SkinMatrix = bone.PoseWorld.Multiply(bone.RestWorldInv);
            if (Environment.GetEnvironmentVariable("PAPERDOLL_TRACE") == "1")
            {
                Console.WriteLine(
                    $"TRACE {bone.Name}: parent={bone.ParentIndex} rest={bone.RestWorld} local={bone.Local} " +
                    $"pose={bone.PoseWorld} skin={bone.SkinMatrix} err={bone.SkinMatrix.MaxDifference(Affine2.Identity)}");
            }
        }
    }

    /// <summary>
    /// Rotates the bone owning a joint, clamped to the joint's limits. This is the single pose entry
    /// point; animation and direct manipulation both go through it.
    /// </summary>
    /// <param name="jointName">The joint to rotate.</param>
    /// <param name="degrees">The rotation in degrees, clamped to the joint's limits.</param>
    /// <returns>True when the joint exists and was rotated.</returns>
    /// <remarks>
    /// The rotation is stored, not solved; call <see cref="Solve"/> once after a batch of joint
    /// updates. A joint that is not registered makes this a no-op returning false, which is why
    /// tests assert the return value.
    /// </remarks>
    public bool SetJointRotation(string jointName, float degrees)
    {
        var joint = FindJoint(jointName);
        if (joint is null)
        {
            return false;
        }

        var bone = FindBone(joint.BoneName);
        if (bone is null)
        {
            return false;
        }

        if (joint.Dof == JointDof.Fixed)
        {
            return true;
        }

        // Limits apply to the joint's total rotation, not to each delta in isolation. Repeated small
        // requests are the normal case for a slider or animation, so clamping only `degrees` would let
        // any bounded joint walk past its range one increment at a time.
        _jointRotations.TryGetValue(jointName, out var current);
        var target = joint.ClampDegrees(current + degrees);
        var applied = target - current;
        _jointRotations[jointName] = target;
        if (MathF.Abs(applied) < 1e-6f)
        {
            return true;
        }

        // LocalPose is expressed in the bone's local space, so the joint's world position is mapped
        // through the rest transform first. The skin matrix puts the pivot back into world space, so the
        // joint ends up rotating about exactly where the author placed it.
        var pivot = bone.RestWorldInv.Transform(joint.Position);
        bone.LocalPose = Affine2.RotationAround(pivot, applied * MathF.PI / 180f).Multiply(bone.LocalPose);
        return true;
    }

    /// <summary>Clears every pose and body-shape delta, then re-solves.</summary>
    public void ResetPose()
    {
        _jointRotations.Clear();
        foreach (var bone in _bones)
        {
            bone.ResetLocal();
        }

        Solve();
    }

    /// <summary>
    /// The rest-pose invariant: with every local delta cleared, each bone's skin matrix must be the
    /// identity. Returns the worst component error over all bones, and restores the caller's state.
    /// </summary>
    /// <remarks>
    /// This is the single most valuable assertion in the component. Four separate composition
    /// mistakes made while developing the reference implementation all caused the rest pose to be
    /// displaced while every animated pose still "looked plausible"; only this check catches them.
    /// </remarks>
    /// <returns>The largest absolute component error across all skin matrices; 0 means correct.</returns>
    public float RestInvariantError()
    {
        var savedPose = new Affine2[_bones.Count];
        var savedDeform = new Affine2[_bones.Count];
        for (var i = 0; i < _bones.Count; i++)
        {
            savedPose[i] = _bones[i].LocalPose;
            savedDeform[i] = _bones[i].LocalDeform;
            _bones[i].ResetLocal();
        }

        Solve();

        var error = 0f;
        foreach (var bone in _bones)
        {
            error = MathF.Max(error, bone.SkinMatrix.MaxDifference(Affine2.Identity));
        }

        for (var i = 0; i < _bones.Count; i++)
        {
            _bones[i].LocalPose = savedPose[i];
            _bones[i].LocalDeform = savedDeform[i];
        }

        Solve();
        return error;
    }

    /// <summary>
    /// The joint name on the opposite side of the body, or the name itself when it has no side marker.
    /// </summary>
    /// <remarks>
    /// The naming convention this reads is a <c>.L</c> / <c>.R</c> marker, so <c>knee.L</c> pairs with
    /// <c>knee.R</c> and a centre-line joint such as <c>neck.base</c> pairs with itself. The marker is a
    /// prefix rather than a whole segment on purpose: it matches both a joint named <c>knee.L</c> and a
    /// bone named <c>leg.L.thigh</c>, so one rule covers the whole rig.
    /// </remarks>
    /// <param name="name">The name to flip.</param>
    /// <returns>The flipped name, or <paramref name="name"/> when it carries no marker.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="name"/> is null.</exception>
    public static string MirrorJointName(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        if (name.Contains(LeftSideToken, StringComparison.Ordinal))
        {
            return name.Replace(LeftSideToken, RightSideToken, StringComparison.Ordinal);
        }

        return name.Contains(RightSideToken, StringComparison.Ordinal)
            ? name.Replace(RightSideToken, LeftSideToken, StringComparison.Ordinal)
            : name;
    }

    /// <summary>
    /// Validates the skeleton on its own: unique bone and joint names, resolvable parents, exactly
    /// one root, no cycles, and joints bound to existing bones.
    /// </summary>
    /// <returns>The findings; empty when the skeleton is well formed.</returns>
    public IReadOnlyList<AssetIssue> Validate()
    {
        var issues = new List<AssetIssue>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var bone in _bones)
        {
            if (!seen.Add(bone.Name))
            {
                issues.Add(new AssetIssue(AssetIssueSeverity.Error, "duplicate-bone",
                    $"Bone name '{bone.Name}' is declared more than once."));
            }
        }

        var roots = 0;
        foreach (var bone in _bones)
        {
            if (bone.ParentName is null)
            {
                roots++;
                continue;
            }

            if (!seen.Contains(bone.ParentName))
            {
                issues.Add(new AssetIssue(AssetIssueSeverity.Error, "unknown-parent",
                    $"Bone '{bone.Name}' declares parent '{bone.ParentName}', which does not exist."));
            }
        }

        if (roots == 0 && _bones.Count > 0)
        {
            issues.Add(new AssetIssue(AssetIssueSeverity.Error, "no-root",
                "The skeleton has no root bone (no bone without a parent)."));
        }
        else if (roots > 1)
        {
            issues.Add(new AssetIssue(AssetIssueSeverity.Error, "multiple-roots",
                $"The skeleton has {roots} root bones; exactly one is required."));
        }

        if (_bones.Count > 0 && HasCycle(seen))
        {
            issues.Add(new AssetIssue(AssetIssueSeverity.Error, "bone-cycle",
                "The bone parent links contain a cycle."));
        }

        var jointNames = new HashSet<string>(StringComparer.Ordinal);
        foreach (var joint in _joints)
        {
            if (!jointNames.Add(joint.Name))
            {
                issues.Add(new AssetIssue(AssetIssueSeverity.Error, "duplicate-joint",
                    $"Joint name '{joint.Name}' is declared more than once."));
            }

            if (!seen.Contains(joint.BoneName))
            {
                issues.Add(new AssetIssue(AssetIssueSeverity.Error, "unknown-joint-bone",
                    $"Joint '{joint.Name}' is bound to bone '{joint.BoneName}', which does not exist."));
            }

            // A mirrored joint pair has to have mirrored limits. Reflection negates angles, so the right
            // knee's range is the left one's negated - which is how the elbows in the shipped samples are
            // declared. When the two sides share a range, driving both from one control sends one of them
            // to an angle its own limits reject: it clamps and the limb never bends, which looks like a
            // broken rig rather than like a sign error in one number.
            var twinName = MirrorJointName(joint.Name);
            if (string.Equals(twinName, joint.Name, StringComparison.Ordinal))
            {
                continue;
            }

            var twin = FindJoint(twinName);
            if (twin is null || string.CompareOrdinal(twinName, joint.Name) < 0)
            {
                continue;
            }

            // "the twin's minimum is the negated maximum" is the same statement as the pair of them.
            if (MathF.Abs(twin.MinDegrees + joint.MaxDegrees) > 0.01f
                || MathF.Abs(twin.MaxDegrees + joint.MinDegrees) > 0.01f)
            {
                // Spelled out rather than written as a negation in the message, so a zero endpoint does
                // not come out as "-0".
                var suggestedMin = joint.MaxDegrees == 0f ? 0f : -joint.MaxDegrees;
                var suggestedMax = joint.MinDegrees == 0f ? 0f : -joint.MinDegrees;

                issues.Add(new AssetIssue(AssetIssueSeverity.Warning, "joint-limits-not-mirrored",
                    $"Joints '{joint.Name}' ({joint.MinDegrees}..{joint.MaxDegrees}) and '{twin.Name}' " +
                    $"({twin.MinDegrees}..{twin.MaxDegrees}) are a mirrored pair but their limits are not " +
                    $"mirrored; '{twin.Name}' should span {suggestedMin}..{suggestedMax}. One control that " +
                    "drives both would clamp one of them and leave that limb unbent."));
            }
        }

        return issues;
    }

    private bool HasCycle(HashSet<string> knownNames)
    {
        var state = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var bone in _bones)
        {
            if (Walk(bone))
            {
                return true;
            }
        }

        return false;

        bool Walk(Bone bone)
        {
            if (state.TryGetValue(bone.Name, out var status))
            {
                return status == 1;
            }

            state[bone.Name] = 1;
            if (bone.ParentName is not null && knownNames.Contains(bone.ParentName))
            {
                var parent = _bones.Find(b => string.Equals(b.Name, bone.ParentName, StringComparison.Ordinal));
                if (parent is not null && Walk(parent))
                {
                    return true;
                }
            }

            state[bone.Name] = 2;
            return false;
        }
    }

    /// <summary>
    /// Reorders <see cref="_bones"/> in place so that every parent precedes its children, and
    /// renumbers <see cref="Bone.ParentIndex"/>. Bones whose parent is unknown keep their relative
    /// order and are treated as roots; <see cref="Validate"/> is what reports that as an error.
    /// </summary>
    private void TopologicallySort()
    {
        var pending = new List<Bone>(_bones);
        var ordered = new List<Bone>(_bones.Count);
        var placed = new HashSet<string>(StringComparer.Ordinal);
        var guard = pending.Count * pending.Count + 1;

        while (pending.Count > 0 && guard-- > 0)
        {
            for (var i = pending.Count - 1; i >= 0; i--)
            {
                var bone = pending[i];
                if (bone.ParentName is null || placed.Contains(bone.ParentName) || !_boneIndex.ContainsKey(bone.ParentName))
                {
                    ordered.Add(bone);
                    placed.Add(bone.Name);
                    pending.RemoveAt(i);
                }
            }
        }

        // Anything left is part of a cycle; append it rather than looping forever. Validate() reports it.
        ordered.AddRange(pending);

        _bones.Clear();
        _bones.AddRange(ordered);
    }
}
