namespace GodotNodeExtension.Component.GodotChart.Marks;

using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;

/// <summary>
/// Identity of a colour scale's state, including the stops of the built-in ramps and the entries of a palette.
/// <para>
/// Geographic marks bake each element's colour into their projection cache, while the scale itself can be edited
/// in place (a new gradient, a new palette): the scale instance and the layout version then stay the same, so the
/// mark's own config hash has to carry the colour state as well or a cached projection keeps painting the old
/// colours. This helper is shared by those marks and by the field image signature so they all see the same state.
/// </para>
/// </summary>
internal static class GeoColorSignature
{
    /// <summary>Signature of the colour scale currently configured on the colour channel.</summary>
    /// <param name="ctx">Frame context to read the scale from.</param>
    /// <returns>State hash of the scale, or 0 when the chart has no colour scale.</returns>
    internal static int Of(MarkContext ctx)
        => Of(ctx.Scales.TryGet(Channel.Color) as IColorScale);

    /// <summary>
    /// Signature of one colour scale: its range, its built-in ramp or palette state, and - for a custom
    /// implementation - the instance itself, since nothing else is known about what it reads.
    /// </summary>
    /// <param name="scale">Scale to identify, or null.</param>
    /// <returns>State hash of the scale, or 0 for null.</returns>
    internal static int Of(IColorScale? scale) => scale switch
    {
        null => 0,
        IClassedColorScale classed => HashCode.Combine(
            classed.Min, classed.Max, SequenceHash(classed.Breaks), SequenceHash(classed.Colours)),
        SequentialColorScale sequential => HashCode.Combine(
            sequential.Min, sequential.Max, SequenceHash(sequential.Gradient)),
        DivergingColorScale diverging => HashCode.Combine(
            diverging.Min, diverging.Max, diverging.MidPoint, diverging.Symmetric,
            diverging.NegativeColor, diverging.MidColor, diverging.PositiveColor),
        IdentityColorScale identity => HashCode.Combine(1, SequenceHash(identity.Palette)),
        ColorScale categorical => HashCode.Combine(
            2, SequenceHash(categorical.Palette), SequenceHash(categorical.Domain)),
        IContinuousColorScale continuous => HashCode.Combine(
            3, continuous.Min, continuous.Max, RuntimeHelpers.GetHashCode(scale)),
        ICategoricalColorScale customCategorical => HashCode.Combine(
            4, SequenceHash(customCategorical.Domain), RuntimeHelpers.GetHashCode(scale)),
        _ => HashCode.Combine(5, RuntimeHelpers.GetHashCode(scale)),
    };

    /// <summary>Order-sensitive hash of a colour, break or gradient list.</summary>
    /// <typeparam name="T">Element type of the list.</typeparam>
    /// <param name="values">Values to hash, or null.</param>
    /// <returns>State hash of the list.</returns>
    internal static int SequenceHash<T>(IReadOnlyList<T>? values)
    {
        if (values is null) return 0;

        var hash = new HashCode();
        foreach (T value in values) hash.Add(value);
        return hash.ToHashCode();
    }
}
