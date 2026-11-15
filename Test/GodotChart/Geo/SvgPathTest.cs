namespace GodotNodeExtension.Tests.GodotChart.Geo;

using GodotNodeExtension.Component.GodotChart.Geo;
using System;
using GdUnit4;
using static GdUnit4.Assertions;

/// <summary>
/// Behaviour specification for the SVG path reader behind <see cref="GeoGeometryBuilder.Path"/>: the commands a
/// drawing tool emits (absolute and relative, with implicit repetition and compact numbers), curves and elliptical
/// arcs flattened into line segments, the fill reading (rings, a ring inside another being a hole) and the stroke
/// reading (one line per subpath), and the drawing tool's y-down canvas mirrored into the frame.
/// </summary>
[TestSuite]
[RequireGodotRuntime]
public class SvgPathTest
{
    /// <summary>A builder that reads the path the way a design tool's canvas is laid out (y up for the test).</summary>
    private static GeoGeometryBuilder Builder() => new() { SvgYDown = false, CurveSegments = 8 };

    /// <summary>Assert two doubles are within <paramref name="eps"/> (IsEqual is exact for doubles).</summary>
    private static void Approx(double actual, double expected, double eps = 1e-9)
        => AssertThat(Math.Abs(actual - expected) <= eps).IsTrue();

    [TestCase]
    public void AFilledPathBecomesRings()
    {
        var feature = Builder().Path("M0 0 L10 0 L10 10 Z").Feature("square");

        AssertThat(feature.Geometry.Kind).IsEqual(GeoShapeKind.Polygon);
        var ring = feature.Geometry.Parts[0];
        AssertThat(ring.Points.Count).IsEqual(3);      // the closing repeat is implicit, as Polygon(...) has it
        AssertThat(ring.IsHole).IsFalse();
        Approx(ring.Points[0].X, 0);
        Approx(ring.Points[2].Y, 10);
    }

    [TestCase]
    public void RelativeCommandsAndImplicitRepetitionAreRead()
    {
        // m/l/h/v are relative; after a moveto, extra pairs are linetos; H and V take one number each.
        var feature = Builder().Path("m 1 2 l 3 0 h 2 v 4 z").Feature();
        var points = feature.Geometry.Parts[0].Points;

        AssertThat(points.Count).IsEqual(4);
        Approx(points[0].X, 1);
        Approx(points[0].Y, 2);
        Approx(points[1].X, 4);
        Approx(points[2].X, 6);      // h 2
        Approx(points[3].Y, 6);      // v 4

        var implicitLine = Builder().Path("M0 0 10 0 10 10").Feature();
        AssertThat(implicitLine.Geometry.Parts[0].Points.Count).IsEqual(3);
    }

    [TestCase]
    public void ARingInsideAnotherIsAHole()
    {
        var feature = Builder()
            .Path("M0 0 L10 0 L10 10 L0 10 Z M2 2 L2 4 L4 4 L4 2 Z")
            .Feature();
        var parts = feature.Geometry.Parts;

        AssertThat(parts.Count).IsEqual(2);
        AssertThat(parts[0].IsHole).IsFalse();
        AssertThat(parts[1].IsHole).IsTrue();
    }

    [TestCase]
    public void ACurveIsFlattenedIntoLineSegments()
    {
        // One cubic at eight segments: nine points, the ends exact and the middle at three quarters of the height.
        var feature = Builder().Path("M0 0 C0 10 10 10 10 0").Feature();
        var points = feature.Geometry.Parts[0].Points;

        AssertThat(points.Count).IsEqual(9);
        Approx(points[0].X, 0);
        Approx(points[0].Y, 0);
        Approx(points[^1].X, 10);
        Approx(points[^1].Y, 0);
        Approx(points[4].Y, 7.5, 1e-6);      // t = 0.5: 3/8 + 3/8 of the two control heights
    }

    [TestCase]
    public void ASmoothQuadraticReflectsTheControlPoint()
    {
        // Q5 10 10 0, then T20 0: the second curve's control point is the reflection of (5, 10) about (10, 0),
        // which is (15, -10) - so the second half of the path bumps the other way.
        var feature = Builder().Path("M0 0 Q5 10 10 0 T20 0").Feature();
        var points = feature.Geometry.Parts[0].Points;

        AssertThat(points.Count).IsEqual(17);      // one point for the moveto, eight per curve
        Approx(points[^1].X, 20);
        Approx(points[^1].Y, 0);
        Approx(points[4].Y, 5, 1e-6);              // the first curve's peak
        Approx(points[12].Y, -5, 1e-6);            // the reflected one
    }

    [TestCase]
    public void AnEllipticalArcIsFlattenedFromItsEndpoints()
    {
        // Half a circle of radius 5 from (0, 0) to (10, 0): the sweep flag picks the side, and every sampled point
        // is five units from the centre - which is what says the centre parameterisation came out right.
        var raw = Builder().Path("M0 0 A5 5 0 0 1 10 0").Feature();
        var points = raw.Geometry.Parts[0].Points;

        AssertThat(points.Count).IsEqual(9);
        foreach (var point in points)
            Approx(Math.Sqrt(((point.X - 5) * (point.X - 5)) + (point.Y * point.Y)), 5, 1e-6);
        Approx(points[4].X, 5, 1e-6);              // the top of the half circle
        Approx(points[4].Y, -5, 1e-6);             // SVG's own coordinates: sweep 1 runs towards -y

        // …and the default reading mirrors that into the frame, where y grows upwards.
        var mirrored = new GeoGeometryBuilder { CurveSegments = 8 }.Path("M0 0 A5 5 0 0 1 10 0").Feature();
        Approx(mirrored.Geometry.Parts[0].Points[4].Y, 5, 1e-6);
    }

    [TestCase]
    public void TheOutlineReadingMakesOneLinePerSubpath()
    {
        // The stroke reading: the same data as a closed polyline (the closing repeat is made explicit) - and a
        // path with two subpaths is two lines, not two rings.
        var feature = Builder().Path("M0 0 L10 0 L10 10 Z M0 0 L5 5", outline: true).Feature();

        AssertThat(feature.Geometry.Kind).IsEqual(GeoShapeKind.LineString);
        AssertThat(feature.Geometry.Parts.Count).IsEqual(2);
        AssertThat(feature.Geometry.Parts[0].Points.Count).IsEqual(4);     // closed
        AssertThat(feature.Geometry.Parts[1].Points.Count).IsEqual(2);     // open
    }

    [TestCase]
    public void TheDrawingToolsYDownIsMirroredIntoTheFrame()
    {
        // A drawing tool's canvas has y growing down; the frame has it growing up, so the default reading flips it.
        var drawn = new GeoGeometryBuilder().Path("M0 5 L5 5", outline: true).Feature();
        Approx(drawn.Geometry.Parts[0].Points[0].Y, -5);

        var exported = new GeoGeometryBuilder { SvgYDown = false }.Path("M0 5 L5 5", outline: true).Feature();
        Approx(exported.Geometry.Parts[0].Points[0].Y, 5);
    }

    [TestCase]
    public void ABrokenPathKeepsWhatWasRead()
    {
        // The second lineto is missing its y: the parse stops there, and the two points it had are still drawn.
        var feature = Builder().Path("M0 0 L10 0 L10", outline: true).Feature();

        AssertThat(feature.Geometry.Parts.Count).IsEqual(1);
        AssertThat(feature.Geometry.Parts[0].Points.Count).IsEqual(2);
    }

    [TestCase]
    public void APathWithNothingToDrawIsRefused()
    {
        // A moveto alone is not a shape: the builder refuses it the way it refuses an empty polygon.
        AssertThat(Refused(() => new GeoGeometryBuilder().Path("M0 0").Feature())).IsTrue();
    }

    /// <summary>Whether the builder refused the path (an argument it cannot draw is an error in the caller).</summary>
    private static bool Refused(Action build)
    {
        try
        {
            build();
            return false;
        }
        catch (ArgumentException)
        {
            return true;
        }
    }
}
