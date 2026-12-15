namespace GodotNodeExtension.Tests.GodotChart;

using GodotNodeExtension.Component.GodotChart.Geo;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using GdUnit4;
using Godot;
using GodotNodeExtension.Component.GodotChart;
using GodotNodeExtension.Example.GodotChart;
using static GdUnit4.Assertions;

/// <summary>
/// The geographic example page on a real rendering device: it is one section per feature, one chart each, and
/// every one of them has to <b>draw a map</b> - ink on the surface, framed on the map file's own extent (a
/// section whose layer is framed on its own points draws bubbles or curves over empty space, which is the
/// mistake this suite exists for). The other example suites check that the scene loads, that its exports are
/// wired and that its kinds appear - none of which notices a page whose charts are framed by the page's own code
/// (the map extent, on a chart that does not exist yet) and end up blank.
/// <para>
/// The page is read the way a reader meets it: the engine lays it out (the window sizes the page, the page sizes
/// its sections), the test scrolls to a section before it measures it, and a section below the fold wires its
/// layers when it comes on screen - so what is measured is what the page really shows, at the size it really
/// gives, and not a size a test chose for it.
/// </para>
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

    /// <summary>Window the page is laid out in: wide enough for a section to be a map, tall enough for the fold.</summary>
    private static readonly Vector2I WindowSize = new(1000, 700);

    [TestCase]
    public async Task EverySectionOfTheGeographicPageDrawsItsMap()
    {
        const string Case = nameof(EverySectionOfTheGeographicPageDrawsItsMap);
        if (ChartRenderHarness.NoRenderingDevice(Case)) return;

        var scene = GD.Load<PackedScene>(ScenePath);
        AssertThat(scene is not null).IsTrue();

        var tree = (SceneTree)Engine.GetMainLoop();
        var window = tree.Root;
        Vector2I previousWindowSize = window.Size;
        Node instance = scene!.Instantiate();
        window.AddChild(instance);
        try
        {
            // A page sizes its sections from the window it is in, so the window is what this test sets - once -
            // and everything after that is the page's own layout.
            window.Size = WindowSize;
            await FramesAsync(tree, 3);

            var views = new List<ChartView>();
            Collect(instance, views);
            AssertThat(views.Count).IsEqual(13);

            var problems = new List<string>();
            var report = new List<string>();
            var scroll = FindScroll(instance);

            for (int index = 0; index < views.Count; index++)
            {
                var view = views[index];

                // The sections below the fold wire their layers when they come on screen, which is what a reader
                // does by scrolling to them: the test scrolls, and gives the engine a frame to wire them.
                if (scroll is not null)
                {
                    scroll.EnsureControlVisible(view);
                    await FramesAsync(tree, 2);
                }
                // The engine gives the page a frame every tick. A page that redraws a section (a rasteriser's
                // picture arriving) rebuilds its chart, and the rebuild is framed in the *following* tick - so the
                // test gives the page two frames around the pump, the same way the engine would.
                if (instance is ChartGeoDemo demo) demo._Process(1.0 / 60.0);
                ChartRenderHarness.Pump(view, 2);
                if (instance is ChartGeoDemo again) again._Process(1.0 / 60.0);
                ChartRenderHarness.Pump(view, 2);

                var image = ChartRenderHarness.Pixels(view);
                if (image is null)
                {
                    problems.Add($"{view.Kind}: no surface");
                    continue;
                }

                var (content, total) = ChartRenderHarness.Measure(image);
                float ratio = (float)content / Math.Max(1, total);
                string size = $"{view.Size.X:F0}x{view.Size.Y:F0}";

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
                if (instance is ChartGeoDemo page
                    && (ReferenceEquals(view, page.HeatMap) || ReferenceEquals(view, page.Contours)))
                {
                    // A ramp is many distinct shades over the field; one flat colour (the bug this catches) is
                    // one. The counts are printed, so a section that fails says how flat it is.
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
                    int bands = areas.Count;
                    if (bands < 8)
                        problems.Add($"{view.Kind}: the field section shows {bands} colour(s), want a ramp");
                    report.Add($"            field colours: " + string.Join(", ", areas
                        .OrderByDescending(entry => entry.Value).Take(5)
                        .Select(entry => $"{entry.Key.ToHtml()} {100.0 * entry.Value / sampled:F1}%")));
                }

                report.Add($"{view.Kind}: {size}, content {ratio:P1}, {framed}");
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
            window.Size = previousWindowSize;
        }
    }

    /// <summary>Let the engine run <paramref name="frames"/> of its own: the page is laid out between them.</summary>
    private static async Task FramesAsync(SceneTree tree, int frames)
    {
        for (int frame = 0; frame < frames; frame++)
            await tree.ToSignal(tree, SceneTree.SignalName.ProcessFrame);
    }

    private static void Collect(Node node, List<ChartView> views)
    {
        if (node is ChartView view) views.Add(view);
        foreach (var child in node.GetChildren())
            Collect(child, views);
    }

    /// <summary>The page's scroll container, or null when it has none: what a reader scrolls the sections with.</summary>
    private static ScrollContainer? FindScroll(Node node)
    {
        if (node is ScrollContainer scroll) return scroll;
        foreach (var child in node.GetChildren())
            if (FindScroll(child) is { } found) return found;
        return null;
    }
}
