namespace GodotNodeExtension.Tests.GodotChart;

using System.Collections.Generic;
using GdUnit4;
using GodotNodeExtension.Component.GodotChart;
using static GdUnit4.Assertions;

/// <summary>
/// Behaviour specification for <see cref="GroupAggregateTransform"/>: one row per group with the first row's
/// labels kept, every aggregate computed over the group, missing values skipped rather than poisoning a group,
/// and a group that has no readable value left with the field unset.
/// </summary>
[TestSuite]
[RequireGodotRuntime]
public class GroupAggregateTransformTest
{
    private static List<DataRow> Sales() =>
    [
        new DataRow(3).Set("region", "North").Set("city", "Oslo").Set("value", 10.0),
        new DataRow(3).Set("region", "South").Set("city", "Rome").Set("value", 4.0),
        new DataRow(3).Set("region", "North").Set("city", "Bergen").Set("value", 30.0),
        new DataRow(3).Set("region", "South").Set("city", "Naples").Set("value", 6.0),
        new DataRow(3).Set("region", "East").Set("city", "Kyiv").Set("value", 20.0),
    ];

    [TestCase]
    public void AGroupBecomesOneRowWithItsFirstRowsLabels()
    {
        var groups = new GroupAggregateTransform
        {
            GroupField = "region",
            Aggregates = [new GroupAggregate(GroupAggregateKind.Sum), new GroupAggregate(GroupAggregateKind.Mean)],
        }.Apply(Sales());

        // Three regions, in the order they first appear; each group keeps the first row it saw - its city, its
        // fields - and gains the two computed ones.
        AssertThat(groups.Count).IsEqual(3);
        AssertThat(groups[0].Get<string>("region")).IsEqual("North");
        AssertThat(groups[0].Get<string>("city")).IsEqual("Oslo");
        AssertThat(groups[0].Get<double>("Sum_value")).IsEqual(40.0);
        AssertThat(groups[0].Get<double>("Mean_value")).IsEqual(20.0);
        AssertThat(groups[1].Get<string>("region")).IsEqual("South");
        AssertThat(groups[1].Get<double>("Sum_value")).IsEqual(10.0);
        AssertThat(groups[2].Get<double>("Sum_value")).IsEqual(20.0);
    }

    [TestCase]
    public void CountCountsTheRowsAndIgnoresTheField()
    {
        var groups = new GroupAggregateTransform
        {
            GroupField = "region",
            Aggregates = [new GroupAggregate(GroupAggregateKind.Count, Field: "city")],
        }.Apply(Sales());

        AssertThat(groups[0].Get<double>("Count_city")).IsEqual(2.0);
        AssertThat(groups[1].Get<double>("Count_city")).IsEqual(2.0);
        AssertThat(groups[2].Get<double>("Count_city")).IsEqual(1.0);
    }

    [TestCase]
    public void AValueThatIsNotANumberIsSkippedInsteadOfPoisoningTheGroup()
    {
        var rows = new List<DataRow>
        {
            new DataRow(2).Set("region", "North").Set("value", 10.0),
            new DataRow(2).Set("region", "North"),                              // no value at all
            new DataRow(2).Set("region", "North").Set("value", "not a number"), // a text where a number belongs
            new DataRow(2).Set("region", "North").Set("value", 30.0),
        };

        var groups = new GroupAggregateTransform
        {
            GroupField = "region",
            Aggregates =
            [
                new GroupAggregate(GroupAggregateKind.Mean),
                new GroupAggregate(GroupAggregateKind.Count),
            ],
        }.Apply(rows);

        // The mean reads the two numbers; the count counts every row of the group.
        AssertThat(groups[0].Get<double>("Mean_value")).IsEqual(20.0);
        AssertThat(groups[0].Get<double>("Count_value")).IsEqual(4.0);
    }

    [TestCase]
    public void AGroupWithoutAReadableValueLeavesTheFieldUnset()
    {
        var rows = new List<DataRow> { new DataRow(1).Set("region", "North") };

        var groups = new GroupAggregateTransform
        {
            GroupField = "region",
            Aggregates = [new GroupAggregate(GroupAggregateKind.Sum)],
        }.Apply(rows);

        AssertThat(groups.Count).IsEqual(1);
        AssertThat(groups[0].Has("Sum_value")).IsFalse();
    }

    [TestCase]
    public void WithoutAggregatesAGroupIsItsFirstRow()
    {
        var groups = new GroupAggregateTransform { GroupField = "region" }.Apply(Sales());

        AssertThat(groups.Count).IsEqual(3);
        AssertThat(groups[0].Fields.Count).IsEqual(3);
    }

    [TestCase]
    public void TheTransformDoesNotEditTheRowsItWasGiven()
    {
        var rows = Sales();

        _ = new GroupAggregateTransform
        {
            GroupField = "region",
            Aggregates = [new GroupAggregate(GroupAggregateKind.Sum)],
        }.Apply(rows);

        AssertThat(rows[0].Has("Sum_value")).IsFalse();
        AssertThat(rows.Count).IsEqual(5);
    }

    [TestCase]
    public void AnEmptyTableGivesAnEmptyResult()
    {
        AssertThat(new GroupAggregateTransform { GroupField = "region" }.Apply([]).Count).IsEqual(0);
    }
}
