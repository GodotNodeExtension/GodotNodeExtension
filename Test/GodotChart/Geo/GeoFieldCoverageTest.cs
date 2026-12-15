namespace GodotNodeExtension.Tests.GodotChart.Geo;

using GodotNodeExtension.Component.GodotChart.Geo;
using System;
using System.Collections.Generic;
using GdUnit4;
using static GdUnit4.Assertions;

/// <summary>
/// Behaviour specification for the coverage mask a field is clipped with (<see cref="GeoFieldCoverage"/>): the
/// geometry decides which pixels of a raster are on the land, and - the part a map notices - the mask's rows live
/// in the frame's projected space, not in its own coordinates. A mask laid out linearly over degrees is off by
/// seven mask rows at the middle of a continent-sized domain, which is what made the field's clipped edge sit
/// clearly beside the drawn coastline.
/// <para>
/// Pure arithmetic over geometry and a rectangle: no canvas, no viewport, no rendering device needed.
/// </para>
/// </summary>
[TestSuite]
[RequireGodotRuntime]
public class GeoFieldCoverageTest
{
    /// <summary>Mask size per axis: what the mark builds at its first resolution level.</summary>
    private const int Pixels = 256;

    /// <summary>Mask column a longitude lands in, and its covered span of rows.</summary>
    private static readonly IGeoFrame Frame = GeoFrames.Wgs84();

    /// <summary>The rectangle the demo page's field spans: the continent's own extent, in degrees.</summary>
    private static readonly GeoBounds Domain = new(-125.0, 24.0, -66.0, 50.0);

    /// <summary>
    /// Web Mercator's own formula, spelled out here rather than asked of the frame: a test that asks the code
    /// under test where a latitude goes would pass for any consistent mistake, which is exactly the bug this
    /// suite is about.
    /// </summary>
    private static double MercatorV(double latitude)
        => Math.Log(Math.Tan((Math.PI / 4.0) + (latitude * Math.PI / 360.0)));

    /// <summary>The mask row a latitude has to be sampled on.</summary>
    private static int RowOf(double latitude)
    {
        double top = MercatorV(Domain.MaxY);
        double bottom = MercatorV(Domain.MinY);
        return (int)Math.Floor((top - MercatorV(latitude)) / (top - bottom) * Pixels);
    }

    /// <summary>The mask cell a frame coordinate falls in, for the cases about filling.</summary>
    private static (int Row, int Column) CellOf(double x, double y)
    {
        var (uLeft, vBottom) = Frame.Normalize(Domain.MinX, Domain.MinY);
        var (uRight, vTop) = Frame.Normalize(Domain.MaxX, Domain.MaxY);
        var (u, v) = Frame.Normalize(x, y);
        return ((int)Math.Floor((vTop - v) / (vTop - vBottom) * Pixels),
                (int)Math.Floor((u - uLeft) / (uRight - uLeft) * Pixels));
    }

    private static bool CoveredAt(short[] mask, double x, double y)
    {
        var (row, column) = CellOf(x, y);
        return mask[(row * Pixels) + column] > 0;
    }

    private static short[] MaskOf(params GeoFeature[] features)
        => GeoFieldCoverage.Rasterize(features, Frame, Domain, Pixels);

    private static GeoFeature Polygon(string id, params (double X, double Y)[] ring)
        => new GeoGeometryBuilder().Polygon(ring).Feature(id, id);

    // ── What is covered ────────────────────────────────────────────────────

    [TestCase]
    public void APixelIsCoveredWhenItIsInsideARingAndNotWhenItIsInAHole()
    {
        var feature = new GeoGeometryBuilder()
            .Polygon((-110.0, 30.0), (-100.0, 30.0), (-100.0, 40.0), (-110.0, 40.0))
            .Hole((-108.0, 32.0), (-102.0, 32.0), (-102.0, 38.0), (-108.0, 38.0))
            .Feature("ring", "ring");

        var mask = MaskOf(feature);

        AssertThat(CoveredAt(mask, -109.0, 39.0)).IsTrue();      // between the ring and the hole
        AssertThat(CoveredAt(mask, -105.0, 35.0)).IsFalse();     // inside the hole
        AssertThat(CoveredAt(mask, -105.0, 42.0)).IsFalse();     // outside the ring altogether
        AssertThat(CoveredAt(mask, -95.0, 35.0)).IsFalse();      // and to the east of it
    }

    [TestCase]
    public void TwoFeaturesThatShareAnEdgeBothCoverIt()
    {
        // The failure an exclusive-or gives: two states that touch erase their shared border, which reads as a
        // crack through the land at exactly the line the map draws.
        var west = Polygon("west", (-110.0, 30.0), (-104.0, 30.0), (-104.0, 40.0), (-110.0, 40.0));
        var east = Polygon("east", (-104.0, 30.0), (-98.0, 30.0), (-98.0, 40.0), (-104.0, 40.0));

        var mask = MaskOf(west, east);

        AssertThat(CoveredAt(mask, -109.5, 35.0)).IsTrue();
        AssertThat(CoveredAt(mask, -104.5, 35.0)).IsTrue();      // west of the shared edge
        AssertThat(CoveredAt(mask, -103.5, 35.0)).IsTrue();      // and east of it, on the same row
        AssertThat(CoveredAt(mask, -103.5, 36.0)).IsTrue();      // plus a row above it, where both overlap
        AssertThat(CoveredAt(mask, -97.0, 35.0)).IsFalse();      // still nothing beyond the pair
    }

    // ── Where the mask's rows are ──────────────────────────────────────────

    [TestCase]
    public void AMasksRowsAreInTheFramesProjectedSpaceAndNotInItsOwnCoordinates()
    {
        // A band from 28 N to 30 N across the whole domain: where it lands is entirely a question of the row
        // convention, and the projection (Web Mercator) puts it far from where degrees alone would.
        var band = Polygon("band", (-125.0, 28.0), (-66.0, 28.0), (-66.0, 30.0), (-125.0, 30.0));

        var mask = MaskOf(band);
        int column = Pixels / 2;

        // The rows the band's own latitudes have to be on, plus a degree clear of each edge: a mask that samples
        // in degrees sits about seven rows above this at 256 px, and the extra degree keeps the check off the
        // pixel the edge lands in.
        AssertThat(mask[(RowOf(29.0) * Pixels) + column] > 0).IsTrue();
        AssertThat(mask[(RowOf(31.0) * Pixels) + column] > 0).IsFalse();
        AssertThat(mask[(RowOf(27.0) * Pixels) + column] > 0).IsFalse();

        // And the covered span is the band itself, within the pixel its edge lands in - what the page draws has
        // to be the band the map would draw.
        var covered = new List<int>();
        for (int row = 0; row < Pixels; row++)
            if (mask[(row * Pixels) + column] > 0) covered.Add(row);
        AssertThat(covered.Count > 0).IsTrue();
        AssertThat(Math.Abs(covered[0] - RowOf(30.0)) <= 1).IsTrue();
        AssertThat(Math.Abs(covered[^1] - RowOf(28.0)) <= 1).IsTrue();
    }

    [TestCase]
    public void ADomainWithoutExtentAndGeometryWithoutPartsGiveAnEmptyMask()
    {
        var band = Polygon("band", (-125.0, 28.0), (-66.0, 28.0), (-66.0, 30.0), (-125.0, 30.0));

        var empty = GeoFieldCoverage.Rasterize([], Frame, Domain, Pixels);
        var degenerate = GeoFieldCoverage.Rasterize([band], Frame, new GeoBounds(-125.0, 24.0, -125.0, 50.0),
                                                    Pixels);

        AssertThat(empty.Length).IsEqual(Pixels * Pixels);
        AssertThat(Array.TrueForAll(empty, entry => entry == 0)).IsTrue();
        AssertThat(Array.TrueForAll(degenerate, entry => entry == 0)).IsTrue();
    }
}
