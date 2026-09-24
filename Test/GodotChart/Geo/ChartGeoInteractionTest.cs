namespace GodotNodeExtension.Tests.GodotChart.Geo;

using System;
using GdUnit4;
using Godot;
using GodotNodeExtension.Component.GodotChart;
using static GdUnit4.Assertions;

/// <summary>
/// The geographic gestures a <see cref="ChartView"/> routes to the map viewport: the wheel zooms around the
/// pointer (the coordinate under it stays put) and the pan button drags the map by the pixels moved. The
/// Cartesian path is untouched - it windows one scale per axis, which a geographic mark does not read.
/// </summary>
[TestSuite]
[RequireGodotRuntime]
public partial class ChartGeoInteractionTest
{
    private static ChartView GeoView()
    {
        var view = ChartRenderHarness.AddView(ChartKind.GeoArea, ChartRenderHarness.ViewSize);
        view.GeoInteraction = ChartGeoInteraction.PanZoom;
        view.PanButton = MouseButton.Middle;
        view.SetValues([("A", 10.0), ("B", 20.0), ("C", 30.0)]);
        ChartRenderHarness.Pump(view, 4);
        return view;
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

            // The button press starts the drag through the node's own path; the moves after it are the map's.
            view._GuiInput(new InputEventMouseButton
            {
                ButtonIndex = MouseButton.Middle,
                Pressed = true,
                Position = content,
            });
            view._GuiInput(new InputEventMouseMotion { Relative = new Vector2(24f, -8f) });
            ChartRenderHarness.Pump(view, 2);

            // The map moved by the pixels the pointer moved, so the coordinate that was under it is now at
            // the pointer's new position.
            var moved = viewport.Project(underContent.X, underContent.Y, plot);
            AssertThat(Math.Abs(moved.X - (content.X + 24f)) < 1f).IsTrue();
            AssertThat(Math.Abs(moved.Y - (content.Y - 8f)) < 1f).IsTrue();

            view._GuiInput(new InputEventMouseButton
            {
                ButtonIndex = MouseButton.Middle,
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
