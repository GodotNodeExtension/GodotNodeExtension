namespace GodotNodeExtension.Tests.GodotChart.Marks;

using System;
using GdUnit4;
using GodotNodeExtension.Component.GodotChart;
using static GdUnit4.Assertions;
using static GodotNodeExtension.Tests.GodotChart.Support.Asserts;

/// <summary>
/// Contract of <see cref="ScaleSet"/>: the per-<see cref="Channel"/> container for resolved scales.
/// Covers set/replace, the throwing <c>Get</c> versus the null-returning <c>TryGet</c>, <c>Has</c>
/// and the <c>Remove</c> result.
/// </summary>
[TestSuite]
[RequireGodotRuntime]
public class ScaleSetTest
{



    [TestCase]
    public void ScaleSetSetReplacesTheSameChannel()
    {
        var scales = new ScaleSet();
        var first = new LinearScale(0, 10);
        var second = new LinearScale(5, 20);

        scales.Set(Channel.Y, first);
        scales.Set(Channel.Y, second);

        AssertThat(ReferenceEquals(scales.Get(Channel.Y), second)).IsTrue();
        Approx(((LinearScale)scales.Get(Channel.Y)).Min, 5, 1e-6);
    }

    [TestCase]
    public void ScaleSetGetThrowsForAnUnsetChannel()
    {
        var scales = new ScaleSet();

        var ex = Throws<Exception>(() => scales.Get(Channel.Y2));

        AssertThat(ex is InvalidOperationException).IsTrue();
        AssertThat(ex!.Message.Contains("Y2")).IsTrue();
    }

    [TestCase]
    public void ScaleSetTryGetAndHasReportConfiguredChannels()
    {
        var scales = new ScaleSet();

        AssertThat(scales.Has(Channel.X)).IsFalse();
        AssertThat(scales.TryGet(Channel.X) is null).IsTrue();

        var scale = new OrdinalScale();
        scales.Set(Channel.X, scale);

        AssertThat(scales.Has(Channel.X)).IsTrue();
        AssertThat(ReferenceEquals(scales.TryGet(Channel.X), scale)).IsTrue();
        AssertThat(scales.Has(Channel.Y)).IsFalse();
    }

    [TestCase]
    public void ScaleSetRemoveReportsWhetherTheChannelWasPresent()
    {
        var scales = new ScaleSet();
        scales.Set(Channel.Y, new LinearScale(0, 1));

        AssertThat(scales.Remove(Channel.Y)).IsTrue();
        AssertThat(scales.Remove(Channel.Y)).IsFalse();
        AssertThat(scales.Has(Channel.Y)).IsFalse();
        AssertThat(scales.Remove(Channel.Y2)).IsFalse();
    }
}
