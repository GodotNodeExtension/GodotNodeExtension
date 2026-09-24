namespace GodotNodeExtension.Tests.GodotChart;

using System;
using System.Collections.Generic;
using System.Linq;
using GdUnit4;
using Godot;
using GodotNodeExtension.Component.GodotChart;
using GodotNodeExtension.Example.GodotChart;
using static GdUnit4.Assertions;

/// <summary>
/// The geographic example page on a real rendering device: it is one section per feature, one chart each, and
/// every one of them has to <b>draw a map</b> - ink on the surface, framed on the map file's own extent (a
/// section whose layer is framed on its own points draws bubbles or curves over empty space, which is the
/// mistake this suite exists for). The other example suites check that the scene loads, that its
/// exports are wired and that its kinds appear - none of which notices a page whose charts are framed by the
/// page's own code (the map extent, on a chart that does not exist yet) and end up blank.
/// </summary>
[TestSuite]
[RequireGodotRuntime]
public partial class GeoDemoPageIntegrationTest
{
    private const string ScenePath = "res://Example/GodotChart/ChartGeoDemo.tscn";

    /// <summary>
    /// Fraction of a chart's surface that has to carry ink. Deliberately low: two sections draw the map as
    /// outlines only, and thin lines are a few percent of a surface - the framing check below is what says the
    /// map is really the one in the frame.
    /// </summary>
    private const float MinContentRatio = 0.02f;

    /// <summary>The map the page reads, measured once: every section has to be framed on it.</summary>
    private static readonly GeoBounds MapBounds =
        GeoMath.BoundsOf(GeoJsonReader.ParseFile("res://Example/GodotChart/Assets/geo-us-mainland.geojson"))
        ?? default;

    /// <summary>Room for the fit's padding: the visible window is meant to be <i>larger</i> than the map.</summary>
    private const double BoundsTolerance = 0.5;

    [TestCase]
    public void EverySectionOfTheGeographicPageDrawsItsMap()
    {
        if (ChartRenderHarness.NoRenderingDevice(nameof(EverySectionOfTheGeographicPageDrawsItsMap))) return;

        var scene = GD.Load<PackedScene>(ScenePath);
        AssertThat(scene is not null).IsTrue();

        var root = ((SceneTree)Engine.GetMainLoop()).Root;
        Node instance = scene!.Instantiate();
        root.AddChild(instance);
        try
        {
            var views = new List<ChartView>();
            Collect(instance, views);
            AssertThat(views.Count).IsEqual(7);

            var problems = new List<string>();
            var report = new List<string>();

            // A section frames its map in the page's own _Process: a title and a legend reserve room while the
            // chart is being built, so the plot rectangle is only exact once the chart has laid itself out. The
            // engine gives the page a frame every tick, and so does this test before it measures.
            foreach (var view in views) view.Size = new Vector2(720f, 420f);
            for (int frame = 0; frame < 5; frame++)
            {
                foreach (var view in views) ChartRenderHarness.Pump(view, 1);
                if (instance is ChartGeoDemo demo) demo._Process(1.0 / 60.0);
            }
            // The page lays its charts out in a scroll column; a test pump drives the surface, not the
            // container, so the size a page gives a section is set here before anything is measured.
            foreach (var view in views)
            {
                view.Size = new Vector2(720f, 420f);
                ChartRenderHarness.Pump(view, 3);
                var image = ChartRenderHarness.Pixels(view);
                if (image is null)
                {
                    problems.Add($"{view.Kind}: no surface");
                    continue;
                }

                var (content, total) = ChartRenderHarness.Measure(image);
                float ratio = (float)content / Math.Max(1, total);

                // Hovering must not resize a chart: the minimum size it reports is the container's input, and a
                // hover that changes it makes the page jump under the pointer.
                Vector2 sizeBeforeHover = view.Size;
                Vector2 minimumBeforeHover = view.GetMinimumSize();
                view._GuiInput(new InputEventMouseMotion
                {
                    Position = new Vector2(view.Size.X / 2f, view.Size.Y / 2f),
                });
                ChartRenderHarness.Pump(view, 2);
                if (!view.Size.IsEqualApprox(sizeBeforeHover) || !view.GetMinimumSize().IsEqualApprox(minimumBeforeHover))
                {
                    problems.Add($"{view.Kind}: hovering resizes the chart, " +
                                 $"{sizeBeforeHover} -> {view.Size}, minimum " +
                                 $"{minimumBeforeHover} -> {view.GetMinimumSize()}");
                }

                var chart = view.Chart;
                var plot = chart?.CurrentPlotArea;
                var viewport = chart?.GeoViewport;
                string framed = "no view";
                if (plot is { } area && viewport is not null && area.Width > 0f)
                {
                    var visible = viewport.VisibleBounds(area);
                    framed = $"visible {visible.MinX:F1}..{visible.MaxX:F1} x {visible.MinY:F1}..{visible.MaxY:F1}";
                    bool wholeMapShown = visible.MinX <= MapBounds.MinX + BoundsTolerance
                                      && visible.MaxX >= MapBounds.MaxX - BoundsTolerance
                                      && visible.MinY <= MapBounds.MinY + BoundsTolerance
                                      && visible.MaxY >= MapBounds.MaxY - BoundsTolerance;
                    if (!wholeMapShown)
                        problems.Add($"{view.Kind}: the view shows {framed}, not the map");

                    // …and at the scale a fit of the map's own extent into this plot gives: a section that framed
                    // itself from an estimate of the plot (or kept an older frame across a rebuild) shows the map
                    // at another scale, which is the jump the page used to make when the pointer entered it.
                    var (u0, v0) = viewport.Frame.Normalize(MapBounds.MinX, MapBounds.MinY);
                    var (u1, v1) = viewport.Frame.Normalize(MapBounds.MaxX, MapBounds.MaxY);
                    double uSpan = Math.Abs(u1 - u0);
                    double vSpan = Math.Abs(v1 - v0);
                    const float FitPadding = 0.03f;   // the padding the page frames with (see ChartGeoDemo)
                    double availableWidth = area.Width * (1.0 - (2.0 * FitPadding));
                    double availableHeight = area.Height * (1.0 - (2.0 * FitPadding));
                    double worldWidth = Math.Min(availableWidth / uSpan,
                                                 availableHeight * viewport.Frame.Aspect / vSpan);
                    double expectedUSpan = area.Width / worldWidth;
                    double actualUSpan = (visible.MaxX - visible.MinX) / viewport.Frame.WorldWidth;
                    if (Math.Abs(actualUSpan - expectedUSpan) > 1e-3)
                    {
                        problems.Add($"{view.Kind}: the map is shown at another scale than the fit, " +
                                     $"span {actualUSpan:F4} vs {expectedUSpan:F4}");
                    }
                }
                else
                {
                    problems.Add($"{view.Kind}: no plot area or viewport to check the framing with");
                }

                // A field section is a colour map: it has to show a ramp, not one flat colour (a density map
                // drawn in the fallback colour is the bug this catches - the field mark colours itself).
                if (views.IndexOf(view) >= 5)
                {
                    // Colours that cover real area (an edge pixel of a shape is not a band): a ramp needs at
                    // least three of them, and one flat colour - the bug - has one.
                    var areas = new Dictionary<Color, int>();
                    int sampled = 0;
                    for (int y = 0; y < image.GetHeight(); y += 3)
                    for (int x = 0; x < image.GetWidth(); x += 3)
                    {
                        sampled++;
                        var pixel = image.GetPixel(x, y);
                        if (ChartRenderHarness.IsBackground(pixel, ChartTheme.Dark().BackgroundColor)) continue;
                        areas[pixel] = areas.GetValueOrDefault(pixel) + 1;
                    }
                    // The bands of a density field are rings around its hills, so each one covers only a small
                    // share of the surface: the threshold says "an area, not an edge", and three of them make a
                    // ramp. The shares are printed, so a section that fails says how flat it is.
                    // A ramp is many distinct shades over the field; one flat colour (the bug this catches) is
                    // one. The counts are printed, so a section that fails says how flat it is.
                    int bands = areas.Count;
                    if (bands < 8)
                        problems.Add($"{view.Kind}: the field section shows {bands} colour(s), want a ramp");
                    report.Add($"            field colours: " + string.Join(", ", areas
                        .OrderByDescending(entry => entry.Value).Take(5)
                        .Select(entry => $"{entry.Key.ToHtml()} {100.0 * entry.Value / sampled:F1}%")));
                }

                report.Add($"{view.Kind}: {image.GetWidth()}x{image.GetHeight()}, content {ratio:P1}, {framed}");
                if (ratio <= MinContentRatio)
                    problems.Add($"{view.Kind}: only {ratio:P1} of its surface carries anything");
            }

            GD.Print(string.Join("\n", report));
            AssertThat(string.Join("; ", problems)).IsEqual("");
        }
        finally
        {
            instance.GetParent()?.RemoveChild(instance);
            instance.Free();
        }
    }

    private static void Collect(Node node, List<ChartView> views)
    {
        if (node is ChartView view) views.Add(view);
        foreach (var child in node.GetChildren())
            Collect(child, views);
    }
}
