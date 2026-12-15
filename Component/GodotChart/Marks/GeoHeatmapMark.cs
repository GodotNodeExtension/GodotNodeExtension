namespace GodotNodeExtension.Component.GodotChart.Marks;

using Geo;
using System;

/// <summary>
/// Reads a table of points as a <b>density heat map</b>: every row is a point, its influence spreads over a kernel
/// of <see cref="GeoFieldMark.FieldRadius"/>, and the sum of all of them is painted with the field's own ramp - so
/// the map answers "where is it dense" with a smooth surface instead of a cloud of dots. It is the reading a
/// bubble map and a hexbin cannot give: the first hides which dots are on top of which, the second cuts the answer
/// into cells.
/// <para>
/// The mark is a field fill over a field built from the rows - <see cref="GeoFieldMark.Accumulate"/> is on - so
/// nothing is drawn at the rows themselves and several rows in one place sum into one hotter spot. Where a
/// <see cref="GeoHexbinMark"/> counts what falls in a cell, a heat map weights every row by distance: a point one
/// <see cref="GeoFieldMark.FieldRadius"/> away still contributes, which is what makes the surface continuous.
/// <see cref="Threshold"/> is what makes it readable - below that fraction of the peak nothing is painted, so the
/// picture ends around the data instead of washing the whole plot with the ramp's palest colour.
/// </para>
/// </summary>
/// <remarks>
/// The picture is the mark's own image, built from the field the mark aggregated. A page that hands it a
/// <see cref="GeoFieldFillMark.Rasterizer"/> gets that node's texture instead, and the threshold is then the
/// rasteriser's business: that texture is made from the field the page gave it, not from this mark's density.
/// </remarks>
public sealed class GeoHeatmapMark : GeoFieldFillMark
{
    /// <summary>
    /// Fraction of the hottest part of the field below which nothing is painted; 0 (the default) paints the whole
    /// field. Raise it to cut the pale skirt off a heat map: at 0.2 every sample below a fifth of the peak is left
    /// transparent, so the map shows the hot spots and where they end. The hit test still reports the density of a
    /// place that is not painted - the threshold is a look, not a hole in the data.
    /// </summary>
    public double Threshold { get; set; }

    private IScalarField? _peakField;
    private int _peakResolution = -1;
    private double _peak = double.NaN;

    /// <summary>
    /// Create a heat map: the rows are summed through a kernel rather than interpolated between, so one spot with
    /// many rows is hotter than one row on its own.
    /// </summary>
    public GeoHeatmapMark() => Accumulate = true;

    /// <inheritdoc />
    protected internal override bool PaintsValue(IScalarField field, double value)
    {
        if (!(Threshold > 0)) return true;
        double peak = PeakDensity(field);
        // A field with no range at all (one value everywhere) has no peak to take a fraction of: it is painted.
        return !(peak > 0) || value >= (peak * Math.Clamp(Threshold, 0.0, 1.0));
    }

    /// <inheritdoc />
    /// <remarks>The threshold is part of what the picture looks like, so it is part of the picture's identity.</remarks>
    protected override int ImageConfig => Threshold.GetHashCode();

    /// <summary>
    /// A heat map's kernels have to overlap: where a station field reads each row as its own bump (a twentieth of
    /// the spread), the density surface wants its rows to sum, so a page that names no radius gets kernels a sixth
    /// of the spread wide - wide enough that the picture is a surface and not a handful of dots.
    /// </summary>
    /// <param name="spread">Widest extent of the rows, in frame units.</param>
    /// <returns>Bandwidth to sum the rows with.</returns>
    protected override double DefaultBandwidth(double spread) => spread / 6.0;

    /// <summary>
    /// The hottest sample of the field, the value the threshold is a fraction of. Read once per field and
    /// sampling resolution - the field itself changes when the rows, the data or the kernel do, and the peak
    /// found depends on how finely the field is sampled - because the picture asks for it once per pixel.
    /// </summary>
    /// <param name="field">Field the values are read from.</param>
    /// <returns>Its highest value, or NaN when it has none.</returns>
    private double PeakDensity(IScalarField field)
    {
        if (ReferenceEquals(_peakField, field) && _peakResolution == Resolution && double.IsFinite(_peak))
            return _peak;
        _peak = TryValueRange(field, Resolution, out _, out double max) ? max : double.NaN;
        _peakField = field;
        _peakResolution = Resolution;
        return _peak;
    }
}
