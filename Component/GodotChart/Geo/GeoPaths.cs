namespace GodotNodeExtension.Component.GodotChart.Geo;

using System;
using System.Collections.Generic;
using Canvas;

/// <summary>
/// Turns geographic geometry into canvas paths in screen coordinates: the one conversion every mark that draws
/// a set of features - a base map's outlines, an area fill, and the clip a field is confined to - has to do
/// first.
/// <para>
/// Rings are projected through the viewport and wound for the fill rule: an outer ring one way, a hole the
/// other. That winding is what makes a polygon with holes come out with holes - in a fill and in a clip alike -
/// and it is also why the projection's own Y flip has to be taken into account (see
/// <see cref="ProjectRing"/>).
/// </para>
/// </summary>
internal static class GeoPaths
{
    /// <summary>Project one ring and wind it for the fill rule: outer rings one way, holes the other.</summary>
    /// <param name="part">Ring to project, in frame coordinates.</param>
    /// <param name="viewport">Viewport to project through.</param>
    /// <param name="plot">Plot rectangle the viewport maps into.</param>
    internal static GeoRing ProjectRing(GeoRing part, GeoViewport viewport, in PlotArea plot)
    {
        var points = new List<GeoPoint>(part.Points.Count);
        foreach (var point in part.Points)
        {
            var screen = viewport.Project(point.X, point.Y, plot);
            points.Add(new GeoPoint(screen.X, screen.Y));
        }

        // The projection flips Y, so the source winding is not the screen winding - which is the one that
        // decides whether a ring carves a hole or fills it.
        bool clockwise = GeoMath.RingIsClockwise(points);
        if (clockwise == part.IsHole) points.Reverse();
        return new GeoRing(points, part.IsHole);
    }

    /// <summary>
    /// Append the area of <paramref name="features"/> to <paramref name="path"/>, in screen coordinates: every
    /// ring of a feature in one subpath (so its holes are carved out of it), features one after another. Only
    /// polygon geometry is an area: a point or a polyline is skipped even when it has three or more points, or
    /// a route would be filled and used as a clip as if it were a closed region.
    /// </summary>
    /// <param name="path">Path to append to; the caller resets it when it does not want what is already in it.</param>
    /// <param name="features">Features to project and append.</param>
    /// <param name="viewport">Viewport to project through.</param>
    /// <param name="plot">Plot rectangle the viewport maps into.</param>
    internal static void Append(IPath2D path, IReadOnlyList<GeoFeature> features, GeoViewport viewport,
                                in PlotArea plot)
    {
        foreach (var feature in features)
        {
            if (feature.Geometry.Kind is not (GeoShapeKind.Polygon or GeoShapeKind.MultiPolygon)) continue;
            foreach (var part in feature.Geometry.Parts)
            {
                if (part.Points.Count < 3) continue;   // a point or a line says nothing about an area
                Append(path, ProjectRing(part, viewport, plot));
            }
        }
    }

    /// <summary>
    /// Whether a frame coordinate is inside any polygon feature: inside one of its outer rings and outside the
    /// holes that belong to that outer ring. Points and polylines cover no area and answer false.
    /// </summary>
    /// <param name="features">Features to test, in frame coordinates.</param>
    /// <param name="x">Horizontal frame coordinate.</param>
    /// <param name="y">Vertical frame coordinate.</param>
    internal static bool Contains(IReadOnlyList<GeoFeature> features, double x, double y)
    {
        ArgumentNullException.ThrowIfNull(features);
        var point = new GeoPoint(x, y);
        foreach (var feature in features)
        {
            if (feature.Geometry.Kind is not (GeoShapeKind.Polygon or GeoShapeKind.MultiPolygon)) continue;
            var parts = feature.Geometry.Parts;
            for (int i = 0; i < parts.Count; i++)
            {
                var outer = parts[i];
                if (outer.IsHole) continue;

                int holeEnd = i + 1;
                while (holeEnd < parts.Count && parts[holeEnd].IsHole) holeEnd++;

                bool inHole = false;
                for (int j = i + 1; j < holeEnd; j++)
                {
                    var hole = parts[j];
                    if (hole.Points.Count >= 3 && GeoMath.PointInPolygon(point, hole.Points))
                    {
                        inHole = true;
                        break;
                    }
                }

                if (!inHole && outer.Points.Count >= 3 && GeoMath.PointInPolygon(point, outer.Points))
                    return true;
                i = holeEnd - 1;
            }
        }
        return false;
    }

    /// <summary>Append one ring that is already projected as a closed subpath.</summary>
    /// <param name="path">Path to append to.</param>
    /// <param name="ring">Projected ring.</param>
    internal static void Append(IPath2D path, GeoRing ring)
    {
        var points = ring.Points;
        if (points.Count < 3) return;

        path.MoveTo((float)points[0].X, (float)points[0].Y);
        for (int i = 1; i < points.Count; i++)
            path.LineTo((float)points[i].X, (float)points[i].Y);
        path.Close();
    }
}
