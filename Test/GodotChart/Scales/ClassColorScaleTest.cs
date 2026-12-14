namespace GodotNodeExtension.Tests.GodotChart.Scales;

using System;
using GdUnit4;
using Godot;
using GodotNodeExtension.Component.GodotChart;
using Support;
using static GdUnit4.Assertions;

/// <summary>
/// Behaviour specification for <see cref="ClassColorScale"/>: which class a value falls in (the two open ends
/// included), that every value of a class is painted with the class's own flat colour, the position a class has on
/// a legend's bar, <see cref="ClassColorScale.FromRamp"/>, and the definitions the class refuses.
/// </summary>
[TestSuite]
[RequireGodotRuntime]
public class ClassColorScaleTest
{
    /// <summary>Four classes over -20…20, cut at -10, 0 and 10.</summary>
    private static ClassColorScale Temperature() => new(
        min: -20.0,
        max: 20.0,
        breaks: [-10.0, 0.0, 10.0],
        colours: [Colors.Blue, Colors.Green, Colors.Yellow, Colors.Red]);

    [TestCase]
    public void AValueFallsIntoTheClassBetweenItsBoundaries()
    {
        var scale = Temperature();

        AssertThat(scale.ClassOf(-30.0)).IsEqual(0);    // below the first boundary: the open first class
        AssertThat(scale.ClassOf(-10.0)).IsEqual(1);    // a value on a boundary belongs to the class above it
        AssertThat(scale.ClassOf(-9.5)).IsEqual(1);
        AssertThat(scale.ClassOf(0.0)).IsEqual(2);
        AssertThat(scale.ClassOf(19.0)).IsEqual(3);
        AssertThat(scale.ClassOf(50.0)).IsEqual(3);     // above the last boundary: the open last class
    }

    [TestCase]
    public void EveryValueOfAClassIsPaintedWithOneColour()
    {
        var scale = Temperature();

        // A class is flat: what makes a classed map read in steps, and what makes its legend a bar of cells.
        AssertThat(scale.MapColor(-19.0).ToHtml()).IsEqual(Colors.Blue.ToHtml());
        AssertThat(scale.MapColor(-11.0).ToHtml()).IsEqual(Colors.Blue.ToHtml());
        AssertThat(scale.MapColor(-5.0).ToHtml()).IsEqual(Colors.Green.ToHtml());
        AssertThat(scale.MapColor(15.0).ToHtml()).IsEqual(Colors.Red.ToHtml());
    }

    [TestCase]
    public void MapGivesAClassItsPositionOnTheBar()
    {
        var scale = Temperature();                     // four classes: 0, 1/3, 2/3, 1

        AssertThat(scale.Map(-30.0)).IsEqual(0.0);
        AssertThat(scale.Map(5.0)).IsEqual(2.0 / 3.0);
        AssertThat(scale.Map(50.0)).IsEqual(1.0);
    }

    [TestCase]
    public void ANonFiniteValueLandsInTheMiddleClass()
    {
        var scale = Temperature();

        AssertThat(scale.ClassOf(double.NaN)).IsEqual(2);
        AssertThat(scale.MapColor(double.PositiveInfinity).ToHtml()).IsEqual(Colors.Yellow.ToHtml());
    }

    [TestCase]
    public void AMissingOrNonNumericValueLandsInTheMiddleClass()
    {
        var scale = Temperature();

        AssertThat(scale.MapColor(null!).ToHtml()).IsEqual(Colors.Yellow.ToHtml());
        AssertThat(scale.MapColor("not a number").ToHtml()).IsEqual(Colors.Yellow.ToHtml());
        AssertThat(scale.Map(null!)).IsEqual(2.0 / 3.0);
        AssertThat(scale.Map("not a number")).IsEqual(2.0 / 3.0);
    }

    [TestCase]
    public void OneClassCoversEverythingWhenThereAreNoBoundaries()
    {
        var scale = new ClassColorScale(0.0, 10.0, [], [Colors.Aqua]);

        AssertThat(scale.ClassOf(-100.0)).IsEqual(0);
        AssertThat(scale.ClassOf(100.0)).IsEqual(0);
        AssertThat(scale.Map(5.0)).IsEqual(0.5);       // one class has no ends to spread over
        AssertThat(scale.MapColor(5.0).ToHtml()).IsEqual(Colors.Aqua.ToHtml());
    }

    [TestCase]
    public void FromRampTakesTheColourOfEachClassAtItsMiddle()
    {
        var ramp = new SequentialColorScale(0.0, 100.0);
        var scale = ClassColorScale.FromRamp(ramp, [25.0, 50.0, 75.0]);

        AssertThat(scale.Breaks.Count).IsEqual(3);
        AssertThat(scale.Colours.Count).IsEqual(4);
        AssertThat(scale.Min).IsEqual(0.0);
        AssertThat(scale.Max).IsEqual(100.0);
        for (int i = 0; i < scale.Colours.Count; i++)
        {
            // The middle of each class, its two open ends running to the ramp's own range.
            double low = i == 0 ? 0.0 : scale.Breaks[i - 1];
            double high = i == 3 ? 100.0 : scale.Breaks[i];
            AssertThat(scale.Colours[i].ToHtml()).IsEqual(ramp.MapColor((low + high) / 2.0).ToHtml());
        }
    }

    [TestCase]
    public void ADefinitionThatCannotBeDrawnIsRefused()
    {
        // Boundaries that do not rise, a colour missing (or one too many), a range that falls: all of them would
        // draw a bar whose cells mean nothing, so the scale refuses them instead.
        AssertThat(Asserts.Throws<ArgumentException>(
            () => GC.KeepAlive(new ClassColorScale(0.0, 10.0, [5.0, 2.0], [Colors.Red, Colors.Green, Colors.Blue]))))
            .IsNotNull();
        AssertThat(Asserts.Throws<ArgumentException>(
            () => GC.KeepAlive(new ClassColorScale(0.0, 10.0, [5.0], [Colors.Red])))).IsNotNull();
        AssertThat(Asserts.Throws<ArgumentException>(
            () => GC.KeepAlive(new ClassColorScale(10.0, 0.0, [], [Colors.Red])))).IsNotNull();
        AssertThat(Asserts.Throws<ArgumentException>(
            () => GC.KeepAlive(new ClassColorScale(0.0, 10.0, [5.0], null!)))).IsNotNull();
    }
}
