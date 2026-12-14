namespace GodotNodeExtension.Tests.GodotChart;

using System.Collections.Generic;
using System.Threading.Tasks;
using GdUnit4;
using Godot;
using GodotNodeExtension.Example.GodotChart;
using GodotNodeExtension.Tests.Support;
using static GdUnit4.Assertions;

/// <summary>
/// The layout helper the Chart example pages use: a wide page keeps the designed column count, while a
/// narrow page stacks its cells instead of squeezing the charts below their content minimum.
/// </summary>
[TestSuite]
[RequireGodotRuntime]
public class ResponsiveGridTest
{
    [TestCase]
    public void AWidePageKeepsItsDesignedColumnsAndANarrowPageStacksThem()
    {
        var host = new Control { Size = new Vector2(900, 400) };
        var grid = new ResponsiveGrid { MaxColumns = 2, MinCellWidth = 300f };
        for (int i = 0; i < 4; i++) grid.AddChild(new ColorRect());
        host.AddChild(grid);

        var root = ((SceneTree)Engine.GetMainLoop()).Root;
        root.AddChild(host);
        try
        {
            AssertThat(grid.Columns).IsEqual(2);
            AssertThat(((Control)grid.GetChild(0)).CustomMinimumSize.X).IsEqual(300f);

            host.Size = new Vector2(500, 400);
            AssertThat(grid.Columns).IsEqual(1);

            host.Size = new Vector2(1600, 400);
            AssertThat(grid.Columns).IsEqual(2);    // MaxColumns still caps the wide page
        }
        finally
        {
            host.GetParent()?.RemoveChild(host);
            host.Free();
        }
    }

    [TestCase]
    public async Task ChartMarksHierarchyDemoStacksItsChartsOnANarrowPage()
    {
        if (ChartRenderHarness.NoRenderingDevice(nameof(ChartMarksHierarchyDemoStacksItsChartsOnANarrowPage)))
            return;

        var log = EngineMessageLog.Attach();
        var host = new Control { Size = new Vector2(500, 900) };
        var demo = GD.Load<PackedScene>("res://Example/GodotChart/ChartMarksHierarchyDemo.tscn")
            .Instantiate<ChartMarksHierarchyDemo>();
        host.AddChild(demo);
        ((SceneTree)Engine.GetMainLoop()).Root.AddChild(host);
        try
        {
            await WaitFramesAsync(6);

            var grid = demo.GetNode<GridContainer>("Scroll/Layout/Grid");
            AssertThat(grid.Columns).IsEqual(1);
            AssertThat(demo.TreemapBinaryChart.Chart is not null).IsTrue();
            AssertThat(demo.TreemapBinaryChart.Size.X >= demo.TreemapBinaryChart.Chart!.MinimumSize.X).IsTrue();
            AssertThat(log.WarningsContaining("below the content minimum").Length).IsEqual(0);
        }
        finally
        {
            host.GetParent()?.RemoveChild(host);
            host.Free();
            log.Detach();
        }
    }

    [TestCase]
    public async Task EveryGridChartDemoFitsItsChartsOnANarrowPage()
    {
        string[] scenes =
        [
            "BasicsDemo.tscn",
            "ChartAnimationDemo.tscn",
            "ChartCallbacksDemo.tscn",
            "ChartMarksCartesianDemo.tscn",
            "ChartMarksHierarchyDemo.tscn",
            "ChartMarksPolarDemo.tscn",
            "ChartRendererDemo.tscn",
            "ChartScaleDemo.tscn",
            "ChartThemeDemo.tscn",
            "ChartViewFieldsDemo.tscn",
            "ChartViewHooksDemo.tscn",
        ];

        var log = EngineMessageLog.Attach();
        var problems = new List<string>();
        var root = ((SceneTree)Engine.GetMainLoop()).Root;
        try
        {
            foreach (string sceneName in scenes)
            {
                var host = new Control { Size = new Vector2(450, 900) };
                var demo = GD.Load<PackedScene>($"res://Example/GodotChart/{sceneName}").Instantiate();
                host.AddChild(demo);
                root.AddChild(host);
                try
                {
                    await WaitFramesAsync(4);
                    int warnings = log.WarningsContaining("below the content minimum").Length;
                    if (warnings > 0)
                        problems.Add($"{sceneName}: {warnings} below-minimum warning(s)");
                }
                finally
                {
                    host.GetParent()?.RemoveChild(host);
                    host.Free();
                }
            }

            AssertThat(string.Join("; ", problems)).IsEqual("");
        }
        finally
        {
            log.Detach();
        }
    }

    [TestCase]
    public async Task ChartRendererDemoGivesTheCanvasApiChartItsMinimumHeight()
    {
        var log = EngineMessageLog.Attach();
        var host = new Control { Size = new Vector2(1000, 800) };
        var demo = GD.Load<PackedScene>("res://Example/GodotChart/ChartRendererDemo.tscn")
            .Instantiate<ChartRendererDemo>();
        host.AddChild(demo);
        ((SceneTree)Engine.GetMainLoop()).Root.AddChild(host);
        try
        {
            await WaitFramesAsync(6);

            AssertThat(demo.CanvasApiChart.CustomMinimumSize.Y >= 320f).IsTrue();
            AssertThat(log.WarningsContaining("below the content minimum").Length).IsEqual(0);
        }
        finally
        {
            host.GetParent()?.RemoveChild(host);
            host.Free();
            log.Detach();
        }
    }

    private static async Task WaitFramesAsync(int frames)
    {
        var tree = (SceneTree)Engine.GetMainLoop();
        for (int frame = 0; frame < frames; frame++)
            await tree.ToSignal(tree, SceneTree.SignalName.ProcessFrame);
    }
}
