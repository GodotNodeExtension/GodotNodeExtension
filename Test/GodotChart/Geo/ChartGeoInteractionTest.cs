namespace GodotNodeExtension.Tests.GodotChart.Geo;

using System;
using GdUnit4;
using Godot;
using GodotNodeExtension.Component.GodotChart;
using GodotNodeExtension.Component.GodotChart.Marks;
using Support;
using static GdUnit4.Assertions;

/// <summary>
/// The geographic gestures a <see cref="ChartView"/> routes to the map viewport: Ctrl+wheel zooms around the
/// pointer (the coordinate under it stays put) and the pan button drags the map by the pixels moved. A press
/// released without moving is still a click (area selection, OnClick and legend focus keep working), and a
/// double click stays with the Cartesian reset path. The Cartesian path itself is untouched - it windows one
/// scale per axis, which a geographic mark does not read.
/// </summary>
[TestSuite]
[RequireGodotRuntime]
public partial class ChartGeoInteractionTest
{
    /// <summary>
    /// A geographic area view with the defaults under test: <see cref="ChartGeoInteraction.PanZoom"/> and
    /// <see cref="ChartView.PanButton"/> left. The cases deliberately do not reconfigure the gestures, so
    /// they exercise the path a page gets without touching either export.
    /// </summary>
    private static ChartView GeoView()
    {
        var view = ChartRenderHarness.AddView(ChartKind.GeoArea, ChartRenderHarness.ViewSize);
        view.SetValues([("A", 10.0), ("B", 20.0), ("C", 30.0)]);
        ChartRenderHarness.Pump(view, 4);
        return view;
    }

    /// <summary>Press and release the left button at a position, as the engine delivers a click.</summary>
    private static void Click(ChartView view, Vector2 position)
    {
        view._GuiInput(new InputEventMouseButton
        {
            ButtonIndex = MouseButton.Left,
            Pressed = true,
            Position = position,
        });
        view._GuiInput(new InputEventMouseButton
        {
            ButtonIndex = MouseButton.Left,
            Pressed = false,
            Position = position,
        });
    }

    /// <summary>
    /// A screen point that hits the geographic area row <paramref name="rowIndex"/>, found by sampling the
    /// plot - the grid the fallback area geometry builds is not something a case should have to duplicate.
    /// </summary>
    private static Vector2? FindGeoAreaPoint(Chart chart, int rowIndex)
    {
        if (chart.CurrentPlotArea is not { } plot) return null;

        const int steps = 24;
        for (int row = 0; row < steps; row++)
        {
            for (int column = 0; column < steps; column++)
            {
                var point = new Vector2(
                    plot.X + (plot.Width * (column + 0.5f) / steps),
                    plot.Y + (plot.Height * (row + 0.5f) / steps));
                var hit = chart.HitTest(point);
                if (hit is { Hit: true, MarkType: nameof(GeoAreaMark) } && hit.RowIndex == rowIndex)
                    return point;
            }
        }
        return null;
    }

    [TestCase]
    public void TheWheelZoomsAroundThePointer()
    {
        if (ChartRenderHarness.NoRenderingDevice(nameof(TheWheelZoomsAroundThePointer))) return;

        var view = GeoView();
        try
        {
            var chart = view.Chart!;
            var plot = chart.CurrentPlotArea!.Value;
            var viewport = chart.GeoViewport!;
            var anchor = new Vector2(plot.X + (plot.Width * 0.3f), plot.Y + (plot.Height * 0.6f));
            double before = viewport.ZoomLevel;
            var underAnchor = viewport.Unproject(anchor, plot);

            // A plain wheel first: it belongs to the page (the chart leaves it alone), so the map has not moved.
            view._GuiInput(new InputEventMouseButton { ButtonIndex = MouseButton.WheelUp, Pressed = true, Position = anchor });
            ChartRenderHarness.Pump(view, 2);
            AssertThat(viewport.ZoomLevel).IsEqual(before);

            view._GuiInput(new InputEventMouseButton
            {
                ButtonIndex = MouseButton.WheelUp,
                Pressed = true,
                CtrlPressed = true,
                Position = anchor,
            });
            ChartRenderHarness.Pump(view, 2);

            AssertThat(viewport.ZoomLevel > before).IsTrue();

            // The map moved under the wheel, but the coordinate under the pointer did not.
            var after = viewport.Unproject(anchor, plot);
            AssertThat(Math.Abs(after.X - underAnchor.X) < 1e-6).IsTrue();
            AssertThat(Math.Abs(after.Y - underAnchor.Y) < 1e-6).IsTrue();
        }
        finally
        {
            ChartRenderHarness.Release(view);
        }
    }

    [TestCase]
    public void ThePanButtonDragsTheMapByThePixelsMoved()
    {
        if (ChartRenderHarness.NoRenderingDevice(nameof(ThePanButtonDragsTheMapByThePixelsMoved))) return;

        var view = GeoView();
        try
        {
            var chart = view.Chart!;
            var plot = chart.CurrentPlotArea!.Value;
            var viewport = chart.GeoViewport!;
            var content = new Vector2(plot.X + (plot.Width / 2f), plot.Y + (plot.Height / 2f));
            var underContent = viewport.Unproject(content, plot);

            // The default left button press starts the drag through the node's own path; the moves after it
            // are the map's.
            view._GuiInput(new InputEventMouseButton
            {
                ButtonIndex = MouseButton.Left,
                Pressed = true,
                Position = content,
            });
            view._GuiInput(new InputEventMouseMotion
            {
                Relative = new Vector2(24f, -8f),
                ButtonMask = MouseButtonMask.Left,
            });
            ChartRenderHarness.Pump(view, 2);

            // The map moved by the pixels the pointer moved, so the coordinate that was under it is now at
            // the pointer's new position.
            var moved = viewport.Project(underContent.X, underContent.Y, plot);
            AssertThat(Math.Abs(moved.X - (content.X + 24f)) < 1f).IsTrue();
            AssertThat(Math.Abs(moved.Y - (content.Y - 8f)) < 1f).IsTrue();

            view._GuiInput(new InputEventMouseButton
            {
                ButtonIndex = MouseButton.Left,
                Pressed = false,
                Position = content,
            });
        }
        finally
        {
            ChartRenderHarness.Release(view);
        }
    }

    [TestCase]
    public void AClickWithoutDraggingSelectsARegionAndRaisesOnClick()
    {
        if (ChartRenderHarness.NoRenderingDevice(nameof(AClickWithoutDraggingSelectsARegionAndRaisesOnClick))) return;

        var view = GeoView();
        try
        {
            AssertThat(view.PanButton).IsEqual(MouseButton.Left);
            var chart = view.Chart!;
            var point = FindGeoAreaPoint(chart, 1);
            AssertThat(point is not null).IsTrue();
            var hit = chart.HitTest(point!.Value);
            AssertThat(hit is not null && hit.MarkType == nameof(GeoAreaMark)).IsTrue();

            int clicks = 0;
            int clickedRow = -2;
            int selectionEvents = 0;
            int selectedRow = -2;
            chart.OnClick += (_, e) =>
            {
                clicks++;
                clickedRow = e.RowIndex;
            };
            chart.OnSelectionChanged += (_, e) =>
            {
                selectionEvents++;
                selectedRow = e.RowIndex;
            };

            // Press and release without a motion: this is a click, not a pan, and must reach the Cartesian
            // selection / OnClick handling exactly as it did before geographic gestures existed.
            Click(view, point.Value);

            AssertThat(clicks).IsEqual(1);
            AssertThat(clickedRow).IsEqual(hit!.RowIndex);
            AssertThat(selectionEvents).IsEqual(1);
            AssertThat(selectedRow).IsEqual(hit.RowIndex);
            AssertThat(chart.CurrentSelectedRowIndex).IsEqual(hit.RowIndex);
        }
        finally
        {
            ChartRenderHarness.Release(view);
        }
    }

    [TestCase]
    public void AClickOnTheLegendTogglesTheFocusedSeries()
    {
        if (ChartRenderHarness.NoRenderingDevice(nameof(AClickOnTheLegendTogglesTheFocusedSeries))) return;

        var view = ChartRenderHarness.AddView(ChartKind.GeoArea, ChartRenderHarness.ViewSize);
        try
        {
            view.Legend = LegendPosition.Bottom;
            view.SetData(
            [
                TestContexts.Row(("category", "A"), ("value", 10.0), ("series", "North")),
                TestContexts.Row(("category", "B"), ("value", 20.0), ("series", "South")),
            ]);
            ChartRenderHarness.Pump(view, 4);

            var chart = view.Chart!;
            LegendLayout? layout = null;
            chart.LegendRenderer = ctx => layout = ctx.LegendLayout;
            chart.Render();
            AssertThat(layout is not null).IsTrue();
            AssertThat(layout!.Value.Items.Count > 0).IsTrue();

            var item = layout.Value.Items[0];
            var center = new Vector2(item.X + (item.Width * 0.5f), item.Y + (item.Height * 0.5f));
            string? legendClickKey = null;
            chart.OnLegendClick += (_, e) => legendClickKey = e.SeriesKey;

            Click(view, center);

            AssertThat(legendClickKey).IsEqual(item.Key);
            AssertThat(chart.CurrentFocusedSeries).IsEqual(item.Key);
        }
        finally
        {
            ChartRenderHarness.Release(view);
        }
    }

    [TestCase]
    public void ALeftDoubleClickStillReachesTheCartesianReset()
    {
        if (ChartRenderHarness.NoRenderingDevice(nameof(ALeftDoubleClickStillReachesTheCartesianReset))) return;

        var view = ChartRenderHarness.AddView(ChartKind.GeoArea, ChartRenderHarness.ViewSize);
        try
        {
            view.ZoomMode = ChartZoomMode.Both;
            view.SetValues([("A", 10.0), ("B", 20.0), ("C", 30.0)]);
            ChartRenderHarness.Pump(view, 4);

            var chart = view.Chart!;
            AssertThat(chart.TryGetDomain(Channel.Y, out double min, out double max)).IsTrue();
            AssertThat(chart.ZoomDomain(Channel.Y, 0.5)).IsTrue();
            AssertThat(chart.TryGetDomain(Channel.Y, out double zoomMin, out double zoomMax)).IsTrue();
            AssertThat(zoomMax - zoomMin < max - min).IsTrue();

            var plot = chart.CurrentPlotArea!.Value;
            view._GuiInput(new InputEventMouseButton
            {
                ButtonIndex = MouseButton.Left,
                Pressed = true,
                DoubleClick = true,
                Position = new Vector2(plot.X + (plot.Width / 2f), plot.Y + (plot.Height / 2f)),
            });
            ChartRenderHarness.Pump(view, 1);

            AssertThat(chart.TryGetDomain(Channel.Y, out double backMin, out double backMax)).IsTrue();
            AssertThat(Math.Abs((backMax - backMin) - (max - min)) < 1e-6).IsTrue();
        }
        finally
        {
            ChartRenderHarness.Release(view);
        }
    }

    [TestCase]
    public void TheGesturesCanBeTurnedOff()
    {
        if (ChartRenderHarness.NoRenderingDevice(nameof(TheGesturesCanBeTurnedOff))) return;

        var view = GeoView();
        try
        {
            view.GeoInteraction = ChartGeoInteraction.None;
            var chart = view.Chart!;
            var plot = chart.CurrentPlotArea!.Value;
            var viewport = chart.GeoViewport!;
            double before = viewport.ZoomLevel;

            view._GuiInput(new InputEventMouseButton
            {
                ButtonIndex = MouseButton.WheelUp,
                Pressed = true,
                CtrlPressed = true,
                Position = new Vector2(plot.X + (plot.Width / 2f), plot.Y + (plot.Height / 2f)),
            });
            ChartRenderHarness.Pump(view, 2);

            AssertThat(viewport.ZoomLevel).IsEqual(before);
        }
        finally
        {
            ChartRenderHarness.Release(view);
        }
    }
}
