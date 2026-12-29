using System;
using System.Collections.Generic;

namespace GodotNodeExtension.Component.PaperDoll.Model;

/// <summary>How automatic skin weights are derived for a mesh.</summary>
public enum BindingMode
{
    /// <summary>
    /// Weights come from the distance to each candidate bone's segment. Fast and self-contained, and
    /// the only mode that works for geometry floating far away from the skeleton.
    /// </summary>
    Envelope,

    /// <summary>
    /// Weights are inherited from the nearest point on another mesh, so a garment deforms exactly
    /// like the skin underneath it. Falls back to <see cref="Envelope"/> beyond a radius, which is
    /// what makes it safe for hems and capes that hang away from the body.
    /// </summary>
    InheritFromBody,
}

/// <summary>Options controlling <see cref="AutoBinder"/>.</summary>
public sealed class AutoBindOptions
{
    /// <summary>How weights are derived.</summary>
    public BindingMode Mode { get; init; } = BindingMode.Envelope;

    /// <summary>
    /// Bones allowed to influence the mesh. Restricting this is what stops a hand vertex from being
    /// dragged by the opposite leg: in a flat 2D doll there is no volume to separate the two, so
    /// proximity alone is not enough to decide influence.
    /// </summary>
    public required IReadOnlyList<string> CandidateBones { get; init; }

    /// <summary>Radius of the falloff envelope, in design units. Points beyond it get no weight.</summary>
    public float Radius { get; init; } = 220f;

    /// <summary>Exponent of the falloff. Higher values concentrate influence near the bone.</summary>
    public float FalloffPower { get; init; } = 2f;

    /// <summary>Maximum bones influencing one vertex; clamped to <see cref="SkinnedMesh.MaxInfluences"/>.</summary>
    public int MaxInfluences { get; init; } = 2;

    /// <summary>
    /// For <see cref="BindingMode.InheritFromBody"/>: distance beyond which inheritance is abandoned
    /// in favour of the envelope.
    /// </summary>
    public float InheritRadius { get; init; } = 18f;

    /// <summary>The mesh whose weights are inherited from.</summary>
    public SkinnedMesh? SourceMesh { get; init; }
}

/// <summary>
/// Derives per-vertex skin weights without a modelling tool, so an asset can be bound from its JSON
/// alone.
/// </summary>
public static class AutoBinder
{
    /// <summary>
    /// Binds a rest-pose polygon to a skeleton and returns both the weights and the triangulation.
    /// </summary>
    /// <param name="restPoints">The mesh outline in the rest pose.</param>
    /// <param name="skeleton">The skeleton to bind to.</param>
    /// <param name="isClosed">True for a closed polygon.</param>
    /// <param name="options">The binding options.</param>
    /// <returns>The bound mesh.</returns>
    /// <exception cref="ArgumentNullException">Thrown when an argument is null.</exception>
    /// <exception cref="ArgumentException">Thrown when a candidate bone name is unknown.</exception>
    public static SkinnedMesh Bind(
        IReadOnlyList<Vec2> restPoints,
        Skeleton skeleton,
        bool isClosed,
        AutoBindOptions options)
    {
        ArgumentNullException.ThrowIfNull(restPoints);
        ArgumentNullException.ThrowIfNull(skeleton);
        ArgumentNullException.ThrowIfNull(options);

        var candidateIndices = ResolveCandidates(skeleton, options.CandidateBones);
        var points = new Vec2[restPoints.Count];
        for (var i = 0; i < restPoints.Count; i++)
        {
            points[i] = restPoints[i];
        }

        var bindings = options.Mode == BindingMode.InheritFromBody && options.SourceMesh is not null
            ? BindByInheritance(points, skeleton, candidateIndices, options)
            : BindByEnvelope(points, skeleton, candidateIndices, options);

        var tessellation = Tessellator.Triangulate(points, isClosed);
        return new SkinnedMesh
        {
            Rest = points,
            Bindings = bindings,
            IsClosed = isClosed,
            Triangles = tessellation.Triangles,
        };
    }

    private static int[] ResolveCandidates(Skeleton skeleton, IReadOnlyList<string> names)
    {
        ArgumentNullException.ThrowIfNull(names);
        var indices = new int[names.Count];
        for (var i = 0; i < names.Count; i++)
        {
            var index = skeleton.IndexOfBone(names[i]);
            if (index < 0)
            {
                throw new ArgumentException(
                    $"Candidate bone '{names[i]}' does not exist in the skeleton.", nameof(names));
            }

            indices[i] = index;
        }

        return indices;
    }

    private static SkinBinding[] BindByEnvelope(
        Vec2[] points,
        Skeleton skeleton,
        int[] candidateIndices,
        AutoBindOptions options)
    {
        var bindings = new SkinBinding[points.Length];
        var ranked = new (int Bone, float Weight)[candidateIndices.Length];
        var maxInfluences = Math.Clamp(options.MaxInfluences, 1, SkinnedMesh.MaxInfluences);

        for (var v = 0; v < points.Length; v++)
        {
            var point = points[v];
            var count = 0;
            foreach (var boneIndex in candidateIndices)
            {
                var bone = skeleton.Bones[boneIndex];
                var distance = point.DistanceToSegment(bone.Head, bone.Tail);
                if (distance >= options.Radius)
                {
                    continue;
                }

                // A weight of zero exactly on the bone would divide by zero; the clamp keeps the
                // vertex fully attached to the bone it sits on.
                var falloff = MathF.Pow(1f - (distance / options.Radius), options.FalloffPower);
                ranked[count++] = (boneIndex, falloff / MathF.Max(distance, 1f));
            }

            bindings[v] = count == 0
                ? SkinBinding.Rigid(NearestCandidate(point, skeleton, candidateIndices))
                : Normalise(ranked, count, maxInfluences);
        }

        return bindings;
    }

    private static int NearestCandidate(Vec2 point, Skeleton skeleton, int[] candidateIndices)
    {
        var best = candidateIndices[0];
        var bestDistance = float.MaxValue;
        foreach (var boneIndex in candidateIndices)
        {
            var bone = skeleton.Bones[boneIndex];
            var distance = point.DistanceToSegment(bone.Head, bone.Tail);
            if (distance < bestDistance)
            {
                bestDistance = distance;
                best = boneIndex;
            }
        }

        return best;
    }

    private static SkinBinding Normalise((int Bone, float Weight)[] ranked, int count, int maxInfluences)
    {
        var take = Math.Min(count, maxInfluences);
        Array.Sort(ranked, 0, count, Comparer<(int Bone, float Weight)>.Create(
            static (left, right) => right.Weight.CompareTo(left.Weight)));

        var indices = new int[take];
        var weights = new float[take];
        var sum = 0f;
        for (var i = 0; i < take; i++)
        {
            sum += ranked[i].Weight;
        }

        if (sum <= 0f)
        {
            // Every candidate was at distance zero or the falloff underflowed; attach rigidly to the
            // closest one instead of producing an unweighted vertex.
            return SkinBinding.Rigid(ranked[0].Bone);
        }

        for (var i = 0; i < take; i++)
        {
            indices[i] = ranked[i].Bone;
            weights[i] = ranked[i].Weight / sum;
        }

        return new SkinBinding { BoneIndices = indices, Weights = weights };
    }

    private static SkinBinding[] BindByInheritance(
        Vec2[] points,
        Skeleton skeleton,
        int[] candidateIndices,
        AutoBindOptions options)
    {
        var source = options.SourceMesh!;
        var envelopeFallback = BindByEnvelope(points, skeleton, candidateIndices, options);
        var bindings = new SkinBinding[points.Length];

        for (var v = 0; v < points.Length; v++)
        {
            var point = points[v];
            var nearestDistance = float.MaxValue;
            var nearestIndex = -1;
            for (var s = 0; s < source.Rest.Length; s++)
            {
                var distance = point.DistanceTo(source.Rest[s]);
                if (distance < nearestDistance)
                {
                    nearestDistance = distance;
                    nearestIndex = s;
                }
            }

            // Beyond the inherit radius the mesh is hanging away from the body — a hem, a cape, a
            // wide sleeve. Inheriting the nearest surface point there would tie the hem to whatever
            // happens to be closest, so fall back to the bone envelope.
            bindings[v] = nearestIndex >= 0 && nearestDistance <= options.InheritRadius
                ? FilterToCandidates(source.Bindings[nearestIndex], candidateIndices)
                : envelopeFallback[v];
        }

        return bindings;
    }

    /// <summary>
    /// Restricts an inherited binding to the mesh's own candidate bones, so a garment cannot pick up
    /// an influence its owner did not declare.
    /// </summary>
    private static SkinBinding FilterToCandidates(SkinBinding source, int[] candidateIndices)
    {
        var allowed = new HashSet<int>(candidateIndices);
        var keptIndices = new List<int>(source.BoneIndices.Length);
        var keptWeights = new List<float>(source.Weights.Length);
        var sum = 0f;
        for (var i = 0; i < source.BoneIndices.Length; i++)
        {
            if (!allowed.Contains(source.BoneIndices[i]))
            {
                continue;
            }

            keptIndices.Add(source.BoneIndices[i]);
            keptWeights.Add(source.Weights[i]);
            sum += source.Weights[i];
        }

        if (keptIndices.Count == 0)
        {
            return source;
        }

        var weights = new float[keptWeights.Count];
        for (var i = 0; i < weights.Length; i++)
        {
            weights[i] = keptWeights[i] / sum;
        }

        return new SkinBinding { BoneIndices = [.. keptIndices], Weights = weights };
    }
}
