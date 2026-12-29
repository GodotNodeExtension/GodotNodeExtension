using System;
using System.Collections.Generic;

namespace GodotNodeExtension.Component.PaperDoll.Model;

/// <summary>Weights of a single vertex across the bones that influence it.</summary>
/// <remarks>
/// The weights of one vertex sum to 1 within a small tolerance, and at most
/// <see cref="SkinnedMesh.MaxInfluences"/> bones may influence a vertex. Both properties are enforced
/// by <see cref="SkinnedMesh.Validate"/>.
/// </remarks>
public sealed class SkinBinding
{
    /// <summary>The indices into <see cref="Skeleton.Bones"/> that influence this vertex.</summary>
    public required int[] BoneIndices { get; init; }

    /// <summary>The weight of each entry in <see cref="BoneIndices"/>. Sums to 1.</summary>
    public required float[] Weights { get; init; }

    /// <summary>Creates a binding that follows a single bone rigidly.</summary>
    /// <param name="boneIndex">The bone index.</param>
    /// <returns>A binding with weight 1 on that bone.</returns>
    public static SkinBinding Rigid(int boneIndex) => new()
    {
        BoneIndices = [boneIndex],
        Weights = [1f],
    };

    /// <summary>Returns a copy with every weight mirrored through a bone index remap.</summary>
    /// <param name="boneMap">Maps an old bone index to a new one; identity for unmapped indices.</param>
    /// <returns>The remapped binding.</returns>
    public SkinBinding Remap(IReadOnlyList<int> boneMap)
    {
        var indices = new int[BoneIndices.Length];
        for (var i = 0; i < BoneIndices.Length; i++)
        {
            var old = BoneIndices[i];
            indices[i] = (uint)old < (uint)boneMap.Count ? boneMap[old] : old;
        }

        return new SkinBinding { BoneIndices = indices, Weights = (float[])Weights.Clone() };
    }
}

/// <summary>
/// A piece of doll art that deforms: a polygon outline in the rest pose, a frozen triangulation, and
/// a per-vertex skin binding.
/// </summary>
/// <remarks>
/// <para>
/// <b>The triangulation is computed once and never changes.</b> Only the vertex positions move, so
/// neighbouring triangles keep sharing their vertices and the mesh cannot develop seams. This is the
/// property that makes LBS preferable to fitting an affine transform per triangle.
/// </para>
/// <para>
/// <b>Every rest vertex is kept.</b> Triangulation of a polygon whose edges carry evenly spaced
/// collinear points deadlocks unless those points are allowed to form degenerate (zero-area)
/// triangles. Removing them instead would strip the mesh of its deformation degrees of freedom, so
/// the tessellator keeps the whole vertex set and the renderer simply ignores the degenerate
/// triangles.
/// </para>
/// </remarks>
public sealed class SkinnedMesh
{
    /// <summary>Bones that may influence a single vertex. Matches the limit of common skinning shaders.</summary>
    public const int MaxInfluences = 4;

    private Vec2[] _rest = [];
    private SkinBinding[] _bindings = [];
    private Vec2[] _deformed = [];

    /// <summary>The rest-pose outline vertices, in design space.</summary>
    public Vec2[] Rest
    {
        get => _rest;
        init
        {
            _rest = value;
            _deformed = new Vec2[value.Length];
        }
    }

    /// <summary>Per-vertex skin bindings, parallel to <see cref="Rest"/>.</summary>
    public SkinBinding[] Bindings
    {
        get => _bindings;
        init => _bindings = value;
    }

    /// <summary>
    /// Triangle indices into <see cref="Rest"/>, three entries per triangle. Contains degenerate
    /// triangles, which the renderer skips.
    /// </summary>
    public int[] Triangles { get; set; } = [];

    /// <summary>True when the outline is a closed polygon; false for an open strip.</summary>
    public bool IsClosed { get; init; } = true;

    /// <summary>The posed vertex positions. Valid after <see cref="Solve"/>.</summary>
    public ReadOnlySpan<Vec2> Deformed => _deformed;

    /// <summary>Number of vertices.</summary>
    public int VertexCount => _rest.Length;

    /// <summary>
    /// Poses every vertex by blending the skin matrices of its influencing bones. Must be called
    /// after <see cref="Skeleton.Solve"/>.
    /// </summary>
    /// <param name="skeleton">The skeleton whose skin matrices drive the deformation.</param>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="skeleton"/> is null.</exception>
    public void Solve(Skeleton skeleton)
    {
        ArgumentNullException.ThrowIfNull(skeleton);
        if (_deformed.Length != _rest.Length)
        {
            _deformed = new Vec2[_rest.Length];
        }

        for (var v = 0; v < _rest.Length; v++)
        {
            var point = _rest[v];
            var binding = _bindings[v];
            var accumulated = Vec2.Zero;
            for (var k = 0; k < binding.BoneIndices.Length; k++)
            {
                var skin = skeleton.Bones[binding.BoneIndices[k]].SkinMatrix;
                accumulated += skin.Transform(point) * binding.Weights[k];
            }

            _deformed[v] = accumulated;
        }
    }

    /// <summary>
    /// The rest-pose invariant for this mesh: with a cleared pose, every deformed vertex must equal
    /// its rest position. Restores the caller's pose afterwards.
    /// </summary>
    /// <param name="skeleton">The skeleton to evaluate against.</param>
    /// <returns>The largest displacement in design units; 0 means correct.</returns>
    public float RestDeformError(Skeleton skeleton)
    {
        ArgumentNullException.ThrowIfNull(skeleton);

        var saved = new Vec2[_rest.Length];
        Array.Copy(_deformed, saved, Math.Min(_deformed.Length, saved.Length));

        var bonePose = new Affine2[skeleton.Bones.Count];
        var boneDeform = new Affine2[skeleton.Bones.Count];
        for (var i = 0; i < skeleton.Bones.Count; i++)
        {
            bonePose[i] = skeleton.Bones[i].LocalPose;
            boneDeform[i] = skeleton.Bones[i].LocalDeform;
            skeleton.Bones[i].ResetLocal();
        }

        skeleton.Solve();
        Solve(skeleton);

        var error = 0f;
        for (var v = 0; v < _rest.Length; v++)
        {
            error = MathF.Max(error, _deformed[v].DistanceTo(_rest[v]));
        }

        for (var i = 0; i < skeleton.Bones.Count; i++)
        {
            skeleton.Bones[i].LocalPose = bonePose[i];
            skeleton.Bones[i].LocalDeform = boneDeform[i];
        }

        skeleton.Solve();
        Array.Copy(saved, _deformed, Math.Min(_deformed.Length, saved.Length));
        return error;
    }

    /// <summary>Validates bindings against the skeleton and reports the findings.</summary>
    /// <param name="skeleton">The skeleton the mesh is bound to.</param>
    /// <param name="context">A name used in messages, normally the owning slot and variant.</param>
    /// <returns>The findings; empty when the mesh is well formed.</returns>
    public IReadOnlyList<AssetIssue> Validate(Skeleton skeleton, string context)
    {
        ArgumentNullException.ThrowIfNull(skeleton);
        var issues = new List<AssetIssue>();

        if (_bindings.Length != _rest.Length)
        {
            issues.Add(new AssetIssue(AssetIssueSeverity.Error, "binding-count",
                $"{context}: {_rest.Length} vertices but {_bindings.Length} skin bindings."));
            return issues;
        }

        for (var v = 0; v < _bindings.Length; v++)
        {
            var binding = _bindings[v];
            if (binding.BoneIndices.Length == 0 || binding.BoneIndices.Length != binding.Weights.Length)
            {
                issues.Add(new AssetIssue(AssetIssueSeverity.Error, "binding-shape",
                    $"{context}: vertex {v} has {binding.BoneIndices.Length} bone indices and {binding.Weights.Length} weights."));
                continue;
            }

            if (binding.BoneIndices.Length > MaxInfluences)
            {
                issues.Add(new AssetIssue(AssetIssueSeverity.Error, "too-many-influences",
                    $"{context}: vertex {v} is influenced by {binding.BoneIndices.Length} bones; the limit is {MaxInfluences}."));
            }

            var sum = 0f;
            var hasNegative = false;
            var hasNonFinite = false;
            foreach (var weight in binding.Weights)
            {
                hasNegative |= weight < 0f;
                hasNonFinite |= !float.IsFinite(weight);
                sum += weight;
            }

            if (hasNegative)
            {
                issues.Add(new AssetIssue(AssetIssueSeverity.Error, "weights-negative",
                    $"{context}: vertex {v} has a negative skin weight."));
            }

            if (hasNonFinite)
            {
                issues.Add(new AssetIssue(AssetIssueSeverity.Error, "weights-not-finite",
                    $"{context}: vertex {v} has a non-finite skin weight."));
            }

            if (MathF.Abs(sum - 1f) > 1e-3f)
            {
                issues.Add(new AssetIssue(AssetIssueSeverity.Error, "weights-not-normalised",
                    $"{context}: vertex {v} weights sum to {sum:F4} instead of 1."));
            }

            foreach (var boneIndex in binding.BoneIndices)
            {
                if ((uint)boneIndex >= (uint)skeleton.Bones.Count)
                {
                    issues.Add(new AssetIssue(AssetIssueSeverity.Error, "binding-bone-range",
                        $"{context}: vertex {v} references bone index {boneIndex}, but the skeleton has {skeleton.Bones.Count} bones."));
                }
            }
        }

        foreach (var triangle in _trianglesOutOfRange())
        {
            issues.Add(triangle);
        }

        return issues;
    }

    private IEnumerable<AssetIssue> _trianglesOutOfRange()
    {
        for (var t = 0; t + 2 < Triangles.Length; t += 3)
        {
            for (var k = 0; k < 3; k++)
            {
                var index = Triangles[t + k];
                if ((uint)index >= (uint)_rest.Length)
                {
                    yield return new AssetIssue(AssetIssueSeverity.Error, "triangle-index-range",
                        $"Triangle {t / 3} references vertex {index}, but the mesh has {_rest.Length} vertices.");
                    break;
                }
            }
        }
    }
}
