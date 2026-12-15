namespace GodotNodeExtension.Component.GodotChart.Geo;

using System;
using System.Collections.Generic;

/// <summary>
/// Turns geometry into a coverage mask over a rectangle: which pixels of a raster lie inside the features. It is
/// what keeps a field on the land - a temperature or rainfall layer that spilled over the whole plot rectangle
/// would say as much about the sea as about the map.
/// <para>
/// The mask is built by scanline filling each ring into the pixel grid, and it is <b>additive</b>: an outer ring
/// adds, a hole subtracts, and a pixel is covered when the sum is positive. Two features that share an edge
/// therefore both cover it (an exclusive-or would punch the shared borders out of the map).
/// </para>
/// <para>
/// Rows are sampled in the frame's normalized space, not linearly in the frame's own coordinates: a map is
/// projected (Web Mercator stretches with latitude), so a raster laid out linearly in degrees drifts away from
/// the drawn coastline towards the top and the bottom of the domain, and the clipped edge stops following it.
/// </para>
/// <para>
/// Pure arithmetic over the geometry and the rectangle - no canvas, no viewport - so it can be tested on its own.
/// </para>
/// </summary>
public static class GeoFieldCoverage
{
    /// <summary>
    /// Rasterise features into a coverage mask.
    /// </summary>
    /// <param name="features">Geometry to cover; its polygons are read ring by ring.</param>
    /// <param name="frame">The frame the mask's rows are sampled in: it turns coordinates into the normalized world.</param>
    /// <param name="domain">Rectangle the mask covers, in the frame's own coordinates.</param>
    /// <param name="pixels">Mask size per axis: the mask is square, like the raster it masks.</param>
    /// <returns>
    /// A <c>pixels x pixels</c> mask, row by row with row 0 at the northern edge (the same order as the raster it
    /// masks), where a positive entry means the pixel's own sample point is inside the geometry. An empty geometry
    /// (or a degenerate domain) gives an empty mask, which the caller reads as "nothing is covered".
    /// </returns>
    public static short[] Rasterize(IReadOnlyList<GeoFeature> features, IGeoFrame frame, GeoBounds domain, int pixels)
    {
        ArgumentNullException.ThrowIfNull(features);
        ArgumentNullException.ThrowIfNull(frame);

        var mask = new short[Math.Max(0, pixels) * Math.Max(0, pixels)];
        if (pixels <= 1 || domain.IsEmpty || features.Count == 0) return mask;

        // The mask lives in the same space as the raster it masks, and that space is the frame's normalized one:
        // a raster sampled linearly in latitude would drift away from a Mercator map (their spacing differs), and
        // the clipped edge would no longer follow the coastline.
        var (u0, vBottom) = frame.Normalize(domain.MinX, domain.MinY);
        var (u1, vTop) = frame.Normalize(domain.MaxX, domain.MaxY);
        double uSpan = u1 - u0;
        double vSpan = vTop - vBottom;
        if (!(uSpan > 0) || !(vSpan > 0)) return mask;

        foreach (var feature in features)
        {
            foreach (var ring in feature.Geometry.Parts)
            {
                if (ring.Points.Count < 3) continue;
                short weight = ring.IsHole ? (short)-1 : (short)1;

                var points = new (double U, double V)[ring.Points.Count];
                for (int i = 0; i < ring.Points.Count; i++)
                {
                    var (u, v) = frame.Normalize(ring.Points[i].X, ring.Points[i].Y);
                    points[i] = (u, v);
                }

                for (int row = 0; row < pixels; row++)
                {
                    // Rows count downwards, like the image the mask belongs to: row 0 is the northern edge.
                    double v = vTop - ((row + 0.5) / pixels * vSpan);
                    var crossings = new List<double>(8);
                    for (int i = 0, j = points.Length - 1; i < points.Length; j = i++)
                    {
                        double a = points[i].U;
                        double b = points[i].V;
                        double c = points[j].U;
                        double d = points[j].V;
                        if ((b > v) == (d > v)) continue;
                        double t = (v - b) / (d - b);
                        crossings.Add(a + ((c - a) * t));
                    }
                    if (crossings.Count < 2) continue;
                    crossings.Sort();

                    for (int pair = 0; pair + 1 < crossings.Count; pair += 2)
                    {
                        int from = (int)Math.Ceiling(((crossings[pair] - u0) / uSpan * pixels) - 0.5);
                        int to = (int)Math.Floor(((crossings[pair + 1] - u0) / uSpan * pixels) - 0.5);
                        from = Math.Max(from, 0);
                        to = Math.Min(to, pixels - 1);
                        for (int column = from; column <= to; column++)
                        {
                            int at = (row * pixels) + column;
                            mask[at] = (short)Math.Clamp(mask[at] + weight, -30000, 30000);
                        }
                    }
                }
            }
        }

        return mask;
    }
}
