namespace GodotNodeExtension.Tests.GodotChart.Geo;

using System.Collections.Generic;
using Godot;
using GdUnit4;
using GodotNodeExtension.Component.GodotChart;
using Support;
using static GdUnit4.Assertions;

/// <summary>
/// Behaviour specification for the two field marks over an explicit raster field: the contour strokes one shape
/// per level (and none outside the field), the band mark fills the field in classes - its own grid, or the region
/// a level line encloses - and the hit test samples the field at the pointer.
/// <para>
/// The fill paints the field as an <b>image</b> (one sample per pixel), and the fake canvas a mark test uses
/// refuses images on purpose (<c>LoadImage</c> throws): what the fill draws - the ramp, the smooth edges - is
/// therefore checked on the real backend by the page suite, which reads the texture of every section.
/// </para>
/// </summary>
[TestSuite]
[RequireGodotRuntime]
public class GeoFieldMarkTest
{
    /// <summary>A raster over the unit square whose value is the horizontal coordinate: f(x, y) = x.</summary>
    private static RasterField Plane()
        => new(columns: 2, rows: 2, values: [0.0, 1.0, 0.0, 1.0], domain: new Rect2(0f, 0f, 1f, 1f));

    /// <summary>
    /// A raster over the unit square whose value rises with the horizontal coordinate, on a 3 x 3 grid: two cells
    /// per axis, the left one below the half and the right one above it.
    /// </summary>
    private static RasterField Gradient()
        => new(columns: 3, rows: 3,
               values: [0.0, 0.5, 1.0, 0.0, 0.5, 1.0, 0.0, 0.5, 1.0],
               domain: new Rect2(0f, 0f, 1f, 1f));

    private static Chart ChartWith(FakeCanvas2D canvas, Mark mark)
    {
        var chart = new Chart(canvas) { Width = 400f, Height = 300f };
        chart.SetGeoFrame(GeoFrames.CustomPlane(0.0, 0.0, 1.0, 1.0));
        chart.Mark(mark);
        chart.SetGeoViewport(0.5, 0.5, 8.0);
        return chart;
    }

    /// <summary>Draw the mark and report what it asked the canvas for.</summary>
    private static FakeCanvas2D Draw(Mark mark)
    {
        var canvas = new FakeCanvas2D();
        using var chart = ChartWith(canvas, mark);
        chart.Render();
        return canvas;
    }

    [TestCase]
    public void TheContourStrokesOneShapePerLevel()
    {
        var canvas = Draw(new GeoContourMark { Field = Plane(), Levels = [0.25, 0.75], Resolution = 16 });

        AssertThat(canvas.StrokeCount).IsEqual(2);
        AssertThat(canvas.NonFiniteCoordinateCount).IsEqual(0);
    }

    [TestCase]
    public void TheContourDerivesFiveLevelsWhenNoneAreGiven()
    {
        var canvas = Draw(new GeoContourMark { Field = Plane(), Resolution = 16 });

        AssertThat(canvas.StrokeCount).IsEqual(5);
    }

    [TestCase]
    public void ALevelOutsideTheFieldDrawsNothing()
    {
        var canvas = Draw(new GeoContourMark { Field = Plane(), Levels = [2.0, -1.0], Resolution = 16 });

        AssertThat(canvas.StrokeCount).IsEqual(0);
    }

    /// <summary>
    /// A field mark with no field handed to it builds one from the rows: their coordinates are the samples and
    /// the size channel is the value, interpolated over the samples' own extent. The contour mark is the one to
    /// ask, because it draws what the field says without rasterising an image (which the fake canvas refuses).
    /// </summary>
    [TestCase]
    public void AFieldMarkBuildsItsFieldFromTheRows()
    {
        var canvas = new FakeCanvas2D();
        var mark = new GeoContourMark { Levels = [0.25, 0.5, 0.75], Resolution = 32 };
        mark.Encode(Channel.X, "lon").Encode(Channel.Y, "lat").Encode(Channel.Size, "value");
        using var chart = new Chart(canvas) { Width = 400f, Height = 300f };
        chart.SetGeoFrame(GeoFrames.CustomPlane(0.0, 0.0, 1.0, 1.0));
        chart.Mark(mark);
        // Zoom 0 on a unit plane: the plot is a little wider than the world, so the whole field is in view (a
        // high zoom shows a window narrower than the samples are apart, and then there is nothing to draw).
        chart.SetGeoViewport(0.5, 0.5, 0.0);
        chart.Data([
            new DataRow(3).Set("lon", 0.2).Set("lat", 0.2).Set("value", 0.0),
            new DataRow(3).Set("lon", 0.8).Set("lat", 0.2).Set("value", 1.0),
            new DataRow(3).Set("lon", 0.2).Set("lat", 0.8).Set("value", 0.0),
            new DataRow(3).Set("lon", 0.8).Set("lat", 0.8).Set("value", 1.0),
        ]);
        chart.Render();

        AssertThat(canvas.StrokeCount).IsEqual(3);
    }

    /// <summary>How many fills the chart itself makes (a background): the baseline a mark's own fills are read against.</summary>
    private static int FillsOfAnEmptyChart()
    {
        var canvas = new FakeCanvas2D();
        using var chart = ChartWith(canvas, new GeoAreaMark { Features = [] });
        chart.Render();
        return canvas.FillCount;
    }

    /// <summary>How many rects the chart itself draws (a background): the baseline a mark's own cells are read against.</summary>
    private static int RectsOfAnEmptyChart()
    {
        var canvas = new FakeCanvas2D();
        using var chart = ChartWith(canvas, new GeoAreaMark { Features = [] });
        chart.Render();
        return canvas.Rects.Count;
    }

    /// <summary>The rects of a mark's own drawing, with the chart's background left out.</summary>
    private static List<(float X, float Y, float W, float H)> CellsOf(FakeCanvas2D canvas)
    {
        var cells = new List<(float X, float Y, float W, float H)>();
        for (int i = RectsOfAnEmptyChart(); i < canvas.Rects.Count; i++) cells.Add(canvas.Rects[i]);
        return cells;
    }

    /// <summary>Size the unit square takes on screen, to measure the mark's cells against.</summary>
    private static (float Width, float Height) DomainOnScreen(Chart chart)
    {
        var plot = chart.CurrentPlotArea!.Value;
        var viewport = chart.GeoViewport!;
        var corner = viewport.Project(0.0, 0.0, plot);
        var opposite = viewport.Project(1.0, 1.0, plot);
        return (Mathf.Abs(opposite.X - corner.X), Mathf.Abs(opposite.Y - corner.Y));
    }

    [TestCase]
    public void TheBandMarkFillsTheFieldsOwnGridAsCells()
    {
        // The classes are the field's own grid: a 3 x 3 raster has two cells per axis whatever Resolution says, so
        // the map is the data itself - one square per reading - and a row of one class is a single run.
        var canvas = new FakeCanvas2D();
        var field = new RasterField(columns: 3, rows: 3,
                                    values: [0.0, 0.0, 0.0, 0.0, 0.0, 0.0, 1.0, 1.0, 1.0],
                                    domain: new Rect2(0f, 0f, 1f, 1f));
        var mark = new GeoFieldBandMark { Field = field, Breaks = [0.5], Resolution = 64 };
        using var chart = ChartWith(canvas, mark);
        chart.Render();

        var (width, height) = DomainOnScreen(chart);
        var cells = CellsOf(canvas);
        AssertThat(cells.Count).IsEqual(2);                       // the bottom row of cells, then the top one
        foreach (var cell in cells)
        {
            AssertThat(Mathf.Abs(cell.W - width) < 0.01f).IsTrue();
            AssertThat(Mathf.Abs(cell.H - (height / 2f)) < 0.01f).IsTrue();
        }

        // …and they meet on the grid line between the two rows: contiguous cells, no gap and no overlap.
        AssertThat(Mathf.Abs(Mathf.Abs(cells[0].Y - cells[1].Y) - (height / 2f)) < 0.01f).IsTrue();
        AssertThat(canvas.NonFiniteCoordinateCount).IsEqual(0);
        AssertThat(canvas.NegativeSizeRectCount).IsEqual(0);
    }

    [TestCase]
    public void TheBandMarkFillsAClassInOnePath()
    {
        // A class is one fill however many cells carry it: the runs of a class are laid in one path, so a 5 x 5
        // field costs two fills and one rectangle per row and class - not one fill per cell.
        var canvas = new FakeCanvas2D();
        var field = new RasterField(columns: 5, rows: 5,
                                    values:
                                    [
                                        0.0, 0.0, 0.5, 1.0, 1.0,
                                        0.0, 0.0, 0.5, 1.0, 1.0,
                                        0.0, 0.0, 0.5, 1.0, 1.0,
                                        0.0, 0.0, 0.5, 1.0, 1.0,
                                        0.0, 0.0, 0.5, 1.0, 1.0,
                                    ],
                                    domain: new Rect2(0f, 0f, 1f, 1f));
        var mark = new GeoFieldBandMark { Field = field, Breaks = [0.5] };
        using var chart = ChartWith(canvas, mark);
        chart.Render();

        AssertThat(canvas.FillCount - FillsOfAnEmptyChart()).IsEqual(2);
        AssertThat(CellsOf(canvas).Count).IsEqual(8);       // four rows of cells, one run per class in each
    }

    [TestCase]
    public void ABandCellWithNoValueIsLeftUnpainted()
    {
        // "No data" is not a colour: the cells over a hole in the field are not filled, so the map under them
        // stays visible instead of being painted with the class a missing value would otherwise fall into.
        var canvas = new FakeCanvas2D();
        var field = new RasterField(columns: 3, rows: 3,
                                    values: [0.0, 0.0, 0.0, 0.0, 0.0, 0.0, double.NaN, double.NaN, double.NaN],
                                    domain: new Rect2(0f, 0f, 1f, 1f), noData: double.NaN);
        var mark = new GeoFieldBandMark { Field = field, Breaks = [0.5] };
        using var chart = ChartWith(canvas, mark);
        chart.Render();

        var (_, height) = DomainOnScreen(chart);
        var cells = CellsOf(canvas);
        AssertThat(cells.Count).IsEqual(1);                  // the bottom row only: the row over the hole is a hole
        AssertThat(Mathf.Abs(cells[0].H - (height / 2f)) < 0.01f).IsTrue();
    }

    [TestCase]
    public void TheBandMarkFillsOneTracedRegionPerBreak()
    {
        // The other cut: one fill for the values below the first break (the domain rectangle), then one per class
        // above a break - each the region its level line encloses, painted in ascending order.
        var canvas = new FakeCanvas2D();
        var mark = new GeoFieldBandMark
        {
            Field = Plane(),
            Breaks = [0.25, 0.5, 0.75],
            Resolution = 16,
            Style = GeoBandStyle.Regions,
        };
        using var chart = ChartWith(canvas, mark);
        chart.Render();

        // The chart paints a background of its own; what the mark fills is what is counted here.
        AssertThat(canvas.FillCount - FillsOfAnEmptyChart()).IsEqual(4);
        AssertThat(canvas.NonFiniteCoordinateCount).IsEqual(0);
    }

    [TestCase]
    public void TheBandMarkClipsToItsGeometryWithAPath()
    {
        // A banded map's field ends at the coast, and the clip is a path - the one thing both ways of cutting the
        // classes have in common, so the cells keep their vector edges on the outline.
        var canvas = new FakeCanvas2D();
        var mark = new GeoFieldBandMark
        {
            Field = Plane(),
            Breaks = [0.5],
            ClipFeatures =
            [
                new GeoGeometryBuilder().Polygon((0.0, 0.0), (1.0, 0.0), (1.0, 1.0), (0.0, 1.0)).Feature("all", "all"),
            ],
        };
        using var chart = ChartWith(canvas, mark);
        chart.Render();

        AssertThat(canvas.ClipPathCount).IsEqual(1);
        AssertThat(canvas.SaveRestoreBalanced).IsTrue();
        AssertThat(canvas.FillCount - FillsOfAnEmptyChart()).IsEqual(2);
    }

    [TestCase]
    public void TheBandMarkTakesItsColoursFromTheClassScale()
    {
        // A categorical colour scale is what a banded map's legend lists: the cells take their colours from the
        // same keys, so the swatches and the classes are the same colours in the same order.
        var canvas = new FakeCanvas2D();
        var mark = new GeoFieldBandMark { Field = Gradient(), Breaks = [0.5] };
        using var chart = ChartWith(canvas, mark);
        chart.Scale(Channel.Color, new ColorScale().Fit(["low", "high"], [Colors.Red, Colors.Blue]));
        chart.Render();

        AssertThat(canvas.FillColors.Contains(Colors.Red)).IsTrue();    // the class below the break
        AssertThat(canvas.FillColors.Contains(Colors.Blue)).IsTrue();   // and the one above it
    }

    [TestCase]
    public void AHitSamplesTheField()
    {
        var canvas = new FakeCanvas2D();
        var mark = new GeoContourMark { Field = Plane(), Levels = [0.5], Resolution = 32 };
        using var chart = ChartWith(canvas, mark);
        chart.Render();

        var plot = chart.CurrentPlotArea!.Value;
        var inside = chart.GeoViewport!.Project(0.5, 0.5, plot);

        // The level 0.5 is the vertical line x = 0.5, so the pointer on it hits and reports the level.
        var hit = chart.HitTest(inside);
        AssertThat(hit is not null).IsTrue();
        AssertThat(hit!.MarkType).IsEqual(nameof(GeoContourMark));
        AssertThat(hit.Label!.Contains("0.5", System.StringComparison.Ordinal)).IsTrue();
    }
}
