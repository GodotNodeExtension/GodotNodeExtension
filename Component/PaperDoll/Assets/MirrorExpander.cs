using System;
using System.Collections.Generic;
using System.Globalization;
using GodotNodeExtension.Component.PaperDoll.Model;
using GodotNodeExtension.Component.PaperDoll.Schema;

namespace GodotNodeExtension.Component.PaperDoll.Assets;

/// <summary>
/// Generates the mirrored twin of a variant that was authored on one side of the body axis.
/// </summary>
/// <remarks>
/// <para>
/// A doll is symmetric: written by hand, half of every asset is a mirrored copy of the other half,
/// and the two copies drift apart the moment either is edited. Authoring one side and generating the
/// other removes that class of bug outright. The source and target sides are identified by the same
/// <c>.L.</c> / <c>.R.</c> name token the skeleton uses, so mirroring a variant also mirrors every
/// bone reference it makes.
/// </para>
/// <para>
/// <b>Mirroring is a data-load step, not a runtime transform.</b> The runtime sees both halves as
/// ordinary variants, which keeps weights, hit testing and ordering free of any "is this mirrored"
/// special case. The alternative — a runtime flip flag — would push the question into every consumer.
/// </para>
/// <para>
/// <b>Winding.</b> Reflecting reverses the polygon's orientation. The outline is re-emitted starting
/// from the mirrored image of the last point and walked backwards, which restores the original
/// winding; otherwise the mirrored half would triangulate with inverted faces and interior fills
/// would come out wrong.
/// </para>
/// </remarks>
public static class MirrorExpander
{
    /// <summary>The default left-side token in bone, slot and variant names.</summary>
    public const string LeftToken = ".L.";

    /// <summary>The default right-side token in bone, slot and variant names.</summary>
    public const string RightToken = ".R.";

    /// <summary>
    /// Swaps a side token in a name. A name without a side token is returned unchanged, so a
    /// centre-line bone such as <c>spine</c> maps to itself.
    /// </summary>
    /// <param name="name">The name to flip.</param>
    /// <param name="leftToken">The left-side token.</param>
    /// <param name="rightToken">The right-side token.</param>
    /// <returns>The flipped name.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="name"/> is null.</exception>
    public static string FlipName(string name, string leftToken = LeftToken, string rightToken = RightToken)
    {
        ArgumentNullException.ThrowIfNull(name);
        if (name.Contains(leftToken, StringComparison.Ordinal))
        {
            return name.Replace(leftToken, rightToken, StringComparison.Ordinal);
        }

        return name.Contains(rightToken, StringComparison.Ordinal)
            ? name.Replace(rightToken, leftToken, StringComparison.Ordinal)
            : name;
    }

    /// <summary>
    /// Mirrors a variant across a vertical axis and re-identifies it for the opposite side.
    /// </summary>
    /// <param name="source">The authored variant.</param>
    /// <param name="axisX">The x coordinate of the mirror axis, normally the design-space centre.</param>
    /// <param name="boneIndexResolver">Maps a bone name to its index, or -1 when unknown.</param>
    /// <param name="leftToken">The left-side token.</param>
    /// <param name="rightToken">The right-side token.</param>
    /// <returns>The mirrored variant, with its bone list and weights remapped.</returns>
    /// <exception cref="ArgumentNullException">Thrown when an argument is null.</exception>
    public static VariantDto Mirror(
        VariantDto source,
        float axisX,
        Func<string, int> boneIndexResolver,
        string leftToken = LeftToken,
        string rightToken = RightToken)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(boneIndexResolver);

        var mirrored = new VariantDto
        {
            Id = FlipName(source.Id, leftToken, rightToken),
            Outline = MirrorOutline(source.Outline, axisX),
            ColorSlots = [.. source.ColorSlots],
            Tags = [.. source.Tags],
            Stroke = source.Stroke,
            Opacity = source.Opacity,
            // The twin is already the mirror of an author-supplied half; mirroring it again would
            // duplicate the whole asset.
            Mirror = false,
        };

        foreach (var boneName in source.Bones)
        {
            mirrored.Bones.Add(FlipName(boneName, leftToken, rightToken));
        }

        if (source.Weights is { } weights)
        {
            mirrored.Weights = MirrorWeights(weights, boneIndexResolver, leftToken, rightToken);
        }

        return mirrored;
    }

    /// <summary>Mirrors an outline across a vertical axis and restores its winding.</summary>
    /// <param name="outline">The authored outline.</param>
    /// <param name="axisX">The x coordinate of the mirror axis.</param>
    /// <returns>The mirrored outline.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="outline"/> is null.</exception>
    public static OutlineDto MirrorOutline(OutlineDto outline, float axisX)
    {
        ArgumentNullException.ThrowIfNull(outline);
        var count = outline.Points.Count / 2;
        var result = new OutlineDto { Closed = outline.Closed };

        if (count == 0)
        {
            return result;
        }

        result.Points.Capacity = outline.Points.Count;
        // Walk the source backwards from its last point. Reflecting a point reverses the polygon's
        // orientation, so reversing the traversal as well keeps the winding of the original.
        for (var i = count - 1; i >= 0; i--)
        {
            var x = outline.Points[i * 2];
            var y = outline.Points[(i * 2) + 1];
            result.Points.Add((2f * axisX) - x);
            result.Points.Add(y);
        }

        return result;
    }

    /// <summary>Remaps the bone names inside an authored weight block.</summary>
    /// <param name="weights">The authored weights.</param>
    /// <param name="boneIndexResolver">Maps a bone name to its index, or -1 when unknown.</param>
    /// <param name="leftToken">The left-side token.</param>
    /// <param name="rightToken">The right-side token.</param>
    /// <returns>The remapped weights.</returns>
    /// <exception cref="ArgumentNullException">Thrown when an argument is null.</exception>
    public static WeightsDto MirrorWeights(
        WeightsDto weights,
        Func<string, int> boneIndexResolver,
        string leftToken = LeftToken,
        string rightToken = RightToken)
    {
        ArgumentNullException.ThrowIfNull(weights);
        ArgumentNullException.ThrowIfNull(boneIndexResolver);

        var result = new WeightsDto();

        // Group by vertex so the resolved names can be ordered by the mirrored bone index. Sorting
        // keeps the two halves byte-for-byte comparable in diagnostics, which makes a divergence
        // between them obvious.
        var vertexCount = Math.Max(weights.Bones.Count, weights.Weights.Count);
        for (var v = 0; v < vertexCount; v++)
        {
            var names = v < weights.Bones.Count ? weights.Bones[v] : [];
            var values = v < weights.Weights.Count ? weights.Weights[v] : [];
            var pairs = new List<(int Index, string Name, float Weight)>(names.Count);
            for (var k = 0; k < names.Count; k++)
            {
                var flipped = FlipName(names[k], leftToken, rightToken);
                var index = boneIndexResolver(flipped);
                var weight = k < values.Count ? values[k] : 0f;
                pairs.Add((index < 0 ? int.MaxValue : index, flipped, weight));
            }

            pairs.Sort(static (left, right) => left.Index.CompareTo(right.Index));

            var outNames = new List<string>(pairs.Count);
            var outWeights = new List<float>(pairs.Count);
            foreach (var (_, name, weight) in pairs)
            {
                outNames.Add(name);
                outWeights.Add(weight);
            }

            result.Bones.Add(outNames);
            result.Weights.Add(outWeights);
        }

        return result;
    }

    /// <summary>
    /// Expands every variant marked <c>mirror</c> in place, appending its twin. The source variant is
    /// kept, so a caller that authored the left half gets both halves.
    /// </summary>
    /// <param name="variants">The variant list to expand.</param>
    /// <param name="axisX">The x coordinate of the mirror axis.</param>
    /// <param name="boneIndexResolver">Maps a bone name to its index, or -1 when unknown.</param>
    /// <param name="issueSink">Receives a finding when a twin cannot be generated.</param>
    /// <param name="context">A name used in messages.</param>
    /// <exception cref="ArgumentNullException">Thrown when an argument is null.</exception>
    public static void ExpandInPlace(
        List<VariantDto> variants,
        float axisX,
        Func<string, int> boneIndexResolver,
        Action<AssetIssue> issueSink,
        string context)
    {
        ArgumentNullException.ThrowIfNull(variants);
        ArgumentNullException.ThrowIfNull(boneIndexResolver);
        ArgumentNullException.ThrowIfNull(issueSink);

        var existing = new HashSet<string>(StringComparer.Ordinal);
        foreach (var variant in variants)
        {
            existing.Add(variant.Id);
        }

        foreach (var variant in variants.ToArray())
        {
            if (!variant.Mirror)
            {
                continue;
            }

            var twin = Mirror(variant, axisX, boneIndexResolver);
            if (string.Equals(twin.Id, variant.Id, StringComparison.Ordinal))
            {
                issueSink(new AssetIssue(AssetIssueSeverity.Error, "mirror-no-op",
                    string.Create(CultureInfo.InvariantCulture,
                        $"{context}: variant '{variant.Id}' is marked mirror but its id contains no side token, " +
                        $"so the twin would overwrite it. Name it with '{LeftToken}'.")));
                continue;
            }

            if (!existing.Add(twin.Id))
            {
                issueSink(new AssetIssue(AssetIssueSeverity.Error, "mirror-collision",
                    $"{context}: mirrored variant '{twin.Id}' already exists, so the authored variant was kept alone."));
                continue;
            }

            variants.Add(twin);
        }
    }
}
