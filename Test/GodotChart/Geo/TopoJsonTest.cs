namespace GodotNodeExtension.Tests.GodotChart.Geo;

using GodotNodeExtension.Component.GodotChart.Geo;
using System;
using System.Collections.Generic;
using GdUnit4;
using static GdUnit4.Assertions;
using static GodotNodeExtension.Tests.GodotChart.Support.Asserts;

/// <summary>
/// Behaviour specification for the TopoJSON half of <see cref="GeoJsonReader"/>: a <c>Topology</c> is converted on
/// the way in - the transform is applied to delta-encoded arcs, an arc shared by two rings has its joint written
/// once, a negative index means the reversed arc, and objects (a <c>GeometryCollection</c> included) become the
/// features a GeoJSON file would have produced.
/// </summary>
[TestSuite]
[RequireGodotRuntime]
public class TopoJsonTest
{

    [TestCase]
    public void ATransformIsAppliedToTheDecodedPositions()
    {
        // Positions are deltas of the previous one, quantised: x = 100 + 0.5 * (the sum of the deltas).
        var features = GeoJsonReader.Parse(
            """
            { "type": "Topology",
              "transform": { "scale": [0.5, 0.5], "translate": [100, 200] },
              "objects": { "cell": { "type": "Polygon", "arcs": [[0]] } },
              "arcs": [ [[0,0],[2,0],[0,4],[-2,-4]] ] }
            """);

        AssertThat(features.Count).IsEqual(1);
        var ring = features[0].Geometry.Parts[0];
        AssertThat(ring.Points.Count).IsEqual(4);
        Approx(ring.Points[0].X, 100);
        Approx(ring.Points[0].Y, 200);
        Approx(ring.Points[1].X, 101);
        Approx(ring.Points[1].Y, 200);
        Approx(ring.Points[2].X, 101);
        Approx(ring.Points[2].Y, 202);
        Approx(ring.Points[3].X, 100);
        Approx(ring.Points[3].Y, 200);

        // A single-geometry object is named by its key: that is how such a document names its one region.
        AssertThat(features[0].Id).IsEqual("cell");
    }

    [TestCase]
    public void ANegativeIndexIsTheArcReversedAndItsJointIsShared()
    {
        // Arc 1 ends where arc 0 does, so the reversed arc starts there: the joint goes into the line once.
        var features = GeoJsonReader.Parse(
            """
            { "type": "Topology",
              "objects": { "route": { "type": "LineString", "arcs": [0, -2] } },
              "arcs": [ [[0,0],[1,0]], [[2,0],[1,0]] ] }
            """);

        var points = features[0].Geometry.Parts[0].Points;
        AssertThat(points.Count).IsEqual(3);
        Approx(points[0].X, 0);
        Approx(points[1].X, 1);     // the end the two arcs share
        Approx(points[2].X, 2);
    }

    [TestCase]
    public void TheRingAfterTheOuterOneIsItsHole()
    {
        var features = GeoJsonReader.Parse(
            """
            { "type": "Topology",
              "objects": { "ring": { "type": "Polygon", "arcs": [[0], [1]] } },
              "arcs": [ [[0,0],[4,0],[4,4],[0,4],[0,0]], [[1,1],[2,1],[2,2],[1,2],[1,1]] ] }
            """);

        var parts = features[0].Geometry.Parts;
        AssertThat(parts.Count).IsEqual(2);
        AssertThat(parts[0].IsHole).IsFalse();
        AssertThat(parts[1].IsHole).IsTrue();
        AssertThat(parts[1].Points.Count).IsEqual(5);
    }

    [TestCase]
    public void AMultiPolygonKeepsEveryRingAndEachHole()
    {
        // Two islands, the second one with a hole: the hole belongs to the polygon that carries it, not to the
        // first one in the object.
        var features = GeoJsonReader.Parse(
            """
            { "type": "Topology",
              "objects": { "islands": { "type": "MultiPolygon", "arcs": [[[0]], [[1], [2]]] } },
              "arcs": [ [[0,0],[1,0],[1,1],[0,0]],
                        [[2,0],[3,0],[3,1],[2,0]],
                        [[2.5,0.2],[2.2,0.2],[2.2,0.4],[2.5,0.2]] ] }
            """);

        var parts = features[0].Geometry.Parts;
        AssertThat(features[0].Geometry.Kind).IsEqual(GeoShapeKind.MultiPolygon);
        AssertThat(parts.Count).IsEqual(3);
        AssertThat(parts[0].IsHole).IsFalse();
        AssertThat(parts[1].IsHole).IsFalse();      // the second island's outer ring
        AssertThat(parts[2].IsHole).IsTrue();       // …and its hole
    }

    [TestCase]
    public void MissingArcsAndAnInvalidOuterRingAreReportedAndSkipped()
    {
        var missingIssues = new List<string>();
        var missing = GeoJsonReader.Parse(
            """
            { "type": "Topology",
              "objects": { "cell": { "type": "Polygon" } },
              "arcs": [] }
            """, missingIssues);

        AssertThat(missing.Count).IsEqual(0);
        AssertThat(missingIssues.Count).IsEqual(1);
        AssertThat(missingIssues[0].Contains("arcs", StringComparison.Ordinal)).IsTrue();

        // The polygon's first ring is a two-point arc: the polygon is skipped as a whole, and the ring after
        // it is not promoted to outer.
        var ringIssues = new List<string>();
        var ring = GeoJsonReader.Parse(
            """
            { "type": "Topology",
              "objects": { "cell": { "type": "Polygon", "arcs": [[0], [1]] } },
              "arcs": [ [[0,0],[1,1]], [[0,0],[1,0],[1,1],[0,0]] ] }
            """, ringIssues);

        AssertThat(ring.Count).IsEqual(0);
        AssertThat(ringIssues.Count).IsEqual(1);
        AssertThat(ringIssues[0].Contains("at least three points", StringComparison.Ordinal)).IsTrue();
    }

    [TestCase]
    public void APointsCoordinatesGoThroughTheTransformButNotTheDeltas()
    {
        var features = GeoJsonReader.Parse(
            """
            { "type": "Topology",
              "transform": { "scale": [2, 2], "translate": [-10, -10] },
              "objects": { "stop": { "type": "Point", "coordinates": [5, 6], "properties": { "name": "Depot" } } },
              "arcs": [] }
            """);

        AssertThat(features.Count).IsEqual(1);
        AssertThat(features[0].Name).IsEqual("Depot");
        var point = features[0].Geometry.Parts[0].Points[0];
        Approx(point.X, 0);     // 2 * 5 - 10
        Approx(point.Y, 2);     // 2 * 6 - 10
    }

    [TestCase]
    public void AGeometryCollectionBecomesOneFeaturePerGeometry()
    {
        var features = GeoJsonReader.Parse(
            """
            { "type": "Topology",
              "objects": { "regions": { "type": "GeometryCollection", "geometries": [
                  { "type": "Polygon", "arcs": [[0]], "id": "north", "properties": { "name": "North", "value": 12 } },
                  { "type": "Polygon", "arcs": [[1]], "id": 7, "properties": {} } ] } },
              "arcs": [ [[0,0],[1,0],[1,1],[0,0]], [[2,0],[3,0],[3,1],[2,0]] ] }
            """);

        AssertThat(features.Count).IsEqual(2);
        AssertThat(features[0].Id).IsEqual("north");
        AssertThat(features[0].Name).IsEqual("North");
        AssertThat(features[0].Properties["value"] is double).IsTrue();
        AssertThat(features[1].Id).IsEqual("7");       // a numeric id, as GeoJSON writes it
    }

    [TestCase]
    public void AnArcIndexThatDoesNotExistIsReportedAndSkipped()
    {
        var issues = new List<string>();
        var features = GeoJsonReader.Parse(
            """
            { "type": "Topology",
              "objects": { "line": { "type": "LineString", "arcs": [0, 5] } },
              "arcs": [ [[0,0],[1,0]] ] }
            """, issues);

        AssertThat(issues.Count).IsEqual(1);
        AssertThat(issues[0].Contains("arc 5", StringComparison.Ordinal)).IsTrue();
        // What could be read is still read: the line is the one arc that exists.
        AssertThat(features.Count).IsEqual(1);
        AssertThat(features[0].Geometry.Parts[0].Points.Count).IsEqual(2);
    }

    [TestCase]
    public void AGeoJsonDocumentIsStillReadThroughTheSameCall()
    {
        // The routing is by the document's own type: a FeatureCollection takes the GeoJSON path untouched, with
        // no transform to apply to its coordinates.
        var features = GeoJsonReader.Parse(
            """
            { "type": "FeatureCollection", "features": [
                { "type": "Feature", "properties": {},
                  "geometry": { "type": "Point", "coordinates": [1, 2] } } ] }
            """);

        AssertThat(features.Count).IsEqual(1);
        var point = features[0].Geometry.Parts[0].Points[0];
        Approx(point.X, 1);
        Approx(point.Y, 2);
    }
}
