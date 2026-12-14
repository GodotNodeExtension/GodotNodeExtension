namespace GodotNodeExtension.Tests.GodotChart.Marks;

using System.Collections.Generic;
using GdUnit4;
using GodotNodeExtension.Component.GodotChart;
using Support;
using static GdUnit4.Assertions;
using static GodotNodeExtension.Tests.GodotChart.Support.Asserts;

/// <summary>
/// Contract of the two shared scale-contribution helpers used by the marks:
/// <see cref="StackScaleHelper.ContributeStackedYScale"/> (the value axis must cover the largest
/// positive stack and the deepest negative one - or normalise to [0, 1]) and
/// <see cref="ScaleContributionHelper.ContributeMinMaxScale"/> (min/max fields padded into a
/// <see cref="LinearScale"/>).
/// </summary>
[TestSuite]
[RequireGodotRuntime]
public class MarkStackingHelperTest
{


    // ── StackScaleHelper ────────────────────────────────────────────────────

    [TestCase]
    public void StackScaleHelperIgnoresNoneAndEmptyData()
    {
        var scales = new ScaleSet();
        var original = new LinearScale(0, 100);
        scales.Set(Channel.Y, original);
        var encodes = TestContexts.XyEncodes("cat", "value");
        var data = new List<DataRow> { TestContexts.Row(("cat", "A"), ("value", 50.0)) };

        StackScaleHelper.ContributeStackedYScale(StackMode.None, scales, encodes, data);
        AssertThat(ReferenceEquals(scales.Get(Channel.Y), original)).IsTrue();

        StackScaleHelper.ContributeStackedYScale(StackMode.Stack, scales, encodes, []);
        AssertThat(ReferenceEquals(scales.Get(Channel.Y), original)).IsTrue();
        Approx(((LinearScale)scales.Get(Channel.Y)).Max, 100, 1e-6);
    }

    [TestCase]
    public void StackScaleHelperCoversTheLargestStackWithHeadroom()
    {
        var scales = new ScaleSet();
        var encodes = TestContexts.XyEncodes("cat", "value");
        var data = new List<DataRow>
        {
            TestContexts.Row(("cat", "A"), ("value", 3.0)),
            TestContexts.Row(("cat", "A"), ("value", 4.0)),   // A total = 7
            TestContexts.Row(("cat", "B"), ("value", 1.0)),
            TestContexts.Row(("cat", "B"), ("value", 2.0)),   // B total = 3
        };

        StackScaleHelper.ContributeStackedYScale(StackMode.Stack, scales, encodes, data);

        var scale = scales.Get(Channel.Y) as LinearScale;
        AssertThat(scale is not null).IsTrue();
        Approx(scale!.Min, 0, 1e-6);
        Approx(scale.Max, 7 * 1.05, 1e-6);
    }

    [TestCase]
    public void StackScaleHelperNormalisesToTheUnitRange()
    {
        var encodes = TestContexts.XyEncodes("cat", "value");

        // Normalize always maps to [0, 1], whatever the values are.
        var normalized = new ScaleSet();
        StackScaleHelper.ContributeStackedYScale(StackMode.Normalize, normalized, encodes,
            [TestContexts.Row(("cat", "A"), ("value", 4.0))]);
        var normalizedScale = normalized.Get(Channel.Y) as LinearScale;
        AssertThat(normalizedScale is not null).IsTrue();
        Approx(normalizedScale!.Min, 0, 1e-6);
        Approx(normalizedScale.Max, 1, 1e-6);
    }

    [TestCase]
    public void StackScaleHelperNormalizeKeepsTheUnitRangeForMixedSignAndAllNegativeData()
    {
        var encodes = TestContexts.XyEncodes("cat", "value");

        // Normalize ignores negative and zero values instead of widening or shrinking the axis, so the
        // fixed [0, 1] range holds for mixed-sign and all-negative categories alike.
        var mixed = new ScaleSet();
        StackScaleHelper.ContributeStackedYScale(StackMode.Normalize, mixed, encodes,
        [
            TestContexts.Row(("cat", "A"), ("value", 30.0)),
            TestContexts.Row(("cat", "A"), ("value", -20.0)),
            TestContexts.Row(("cat", "A"), ("value", 0.0)),
            TestContexts.Row(("cat", "B"), ("value", -5.0)),
        ]);
        var mixedScale = mixed.Get(Channel.Y) as LinearScale;
        AssertThat(mixedScale is not null).IsTrue();
        Approx(mixedScale!.Min, 0, 1e-6);
        Approx(mixedScale.Max, 1, 1e-6);

        var allNegative = new ScaleSet();
        StackScaleHelper.ContributeStackedYScale(StackMode.Normalize, allNegative, encodes,
        [
            TestContexts.Row(("cat", "A"), ("value", -5.0)),
            TestContexts.Row(("cat", "A"), ("value", -3.0)),
        ]);
        var negativeScale = allNegative.Get(Channel.Y) as LinearScale;
        AssertThat(negativeScale is not null).IsTrue();
        Approx(negativeScale!.Min, 0, 1e-6);
        Approx(negativeScale.Max, 1, 1e-6);
    }

    [TestCase]
    public void StackScaleHelperKeepsNegativeStacksBelowTheZeroLine()
    {
        var encodes = TestContexts.XyEncodes("cat", "value");

        // Positive and negative contributions are accumulated separately: a negative value grows the
        // stack downwards instead of shrinking it. All-negative data used to fall back to [0, 1],
        // which drew every bar below the axis and clipped it all away.
        var scales = new ScaleSet();
        StackScaleHelper.ContributeStackedYScale(StackMode.Stack, scales, encodes,
        [
            TestContexts.Row(("cat", "A"), ("value", -5.0)),
            TestContexts.Row(("cat", "A"), ("value", -3.0)),   // A total = -8
            TestContexts.Row(("cat", "B"), ("value", -1.0)),   // B total = -1
        ]);

        var scale = scales.Get(Channel.Y) as LinearScale;
        AssertThat(scale is not null).IsTrue();
        Approx(scale!.Min, -8 * 1.05, 1e-6);               // deepest negative stack, with headroom
        Approx(scale.Max, 1, 1e-6);                        // no positive stack: the unit fallback
    }

    [TestCase]
    public void StackScaleHelperCoversBothSidesOfAMixedSignStack()
    {
        var encodes = TestContexts.XyEncodes("cat", "value");

        var scales = new ScaleSet();
        StackScaleHelper.ContributeStackedYScale(StackMode.Stack, scales, encodes,
        [
            TestContexts.Row(("cat", "A"), ("value", 3.0)),
            TestContexts.Row(("cat", "A"), ("value", -4.0)),   // A: +3 up, -4 down
            TestContexts.Row(("cat", "B"), ("value", 2.0)),
        ]);

        var scale = scales.Get(Channel.Y) as LinearScale;
        AssertThat(scale is not null).IsTrue();
        // The axis has to hold the tallest upward stack and the deepest downward one at once.
        Approx(scale!.Min, -4 * 1.05, 1e-6);
        Approx(scale.Max, 3 * 1.05, 1e-6);
    }

    // ── ScaleContributionHelper ─────────────────────────────────────────────

    [TestCase]
    public void ScaleContributionHelperPadsTheFittedRange()
    {
        var data = new List<DataRow>
        {
            TestContexts.Row(("low", 10.0), ("high", 20.0)),
            TestContexts.Row(("low", 12.0), ("high", 18.0)),
        };

        var scales = new ScaleSet();
        ScaleContributionHelper.ContributeMinMaxScale(scales, data, "low", "high");

        var scale = scales.Get(Channel.Y) as LinearScale;
        AssertThat(scale is not null).IsTrue();
        Approx(scale!.Min, 10 - 0.5, 1e-6);   // 5% of the 10 wide range
        Approx(scale.Max, 20 + 0.5, 1e-6);

        // empty data leaves the scale set alone
        var empty = new ScaleSet();
        ScaleContributionHelper.ContributeMinMaxScale(empty, [], "low", "high");
        AssertThat(empty.Has(Channel.Y)).IsFalse();
    }

    [TestCase]
    public void ScaleContributionHelperOnlyWidensAnExistingLinearScale()
    {
        var data = new List<DataRow> { TestContexts.Row(("low", 10.0), ("high", 20.0)) };

        // already covering the data → the instance is kept, not replaced
        var covering = new ScaleSet();
        var existing = new LinearScale(0, 100);
        covering.Set(Channel.Y, existing);
        ScaleContributionHelper.ContributeMinMaxScale(covering, data, "low", "high");
        AssertThat(ReferenceEquals(covering.Get(Channel.Y), existing)).IsTrue();

        // only partially covering → replaced by the widened range
        var partial = new ScaleSet();
        partial.Set(Channel.Y, new LinearScale(15, 18));
        ScaleContributionHelper.ContributeMinMaxScale(partial, data, "low", "high");
        Approx(((LinearScale)partial.Get(Channel.Y)).Min, 9.5, 1e-6);
        Approx(((LinearScale)partial.Get(Channel.Y)).Max, 20.5, 1e-6);
    }

    [TestCase]
    public void ScaleContributionHelperReplacesNonLinearScalesAndSkipsMissingFields()
    {
        var data = new List<DataRow> { TestContexts.Row(("low", 10.0), ("high", 20.0)) };

        // a non-LinearScale on the channel is silently replaced
        var ordinal = new ScaleSet();
        ordinal.Set(Channel.Y, new OrdinalScale());
        ScaleContributionHelper.ContributeMinMaxScale(ordinal, data, "low", "high");
        AssertThat(ordinal.Get(Channel.Y) is LinearScale).IsTrue();

        // no row carries either field → nothing is fitted
        var missing = new ScaleSet();
        ScaleContributionHelper.ContributeMinMaxScale(missing,
            [TestContexts.Row(("other", 1.0))], "low", "high");
        AssertThat(missing.Has(Channel.Y)).IsFalse();
    }

    [TestCase]
    public void ScaleContributionHelperKeepsEqualBoundsForEqualFields()
    {
        var scales = new ScaleSet();

        ScaleContributionHelper.ContributeMinMaxScale(scales,
        [
            TestContexts.Row(("low", 5.0), ("high", 5.0)),
            TestContexts.Row(("low", 5.0), ("high", 5.0)),
        ], "low", "high");

        var scale = scales.Get(Channel.Y) as LinearScale;
        AssertThat(scale is not null).IsTrue();
        // A zero range yields a degenerate [5, 5] domain, so every value maps onto the same position.
        Approx(scale!.Min, 5, 1e-6);
        Approx(scale.Max, 5, 1e-6);
    }

    /// <summary>
    /// <see cref="ScaleContributionHelper.ContributeRange"/>: the helper for marks whose geometry reaches past
    /// their samples (a violin's density). The scale widens to cover the range and never shrinks, the padding is
    /// applied on both ends, an inverted range changes nothing, and an unbound channel gets a scale of its own.
    /// </summary>
    [TestCase]
    public void ContributeRangeWidensTheScaleAndNeverShrinksIt()
    {
        var scales = new ScaleSet();
        scales.Set(Channel.Y, new LinearScale(0, 10));

        ScaleContributionHelper.ContributeRange(scales, Channel.Y, 12, 20, padding: 0.5);
        Approx(((LinearScale)scales.Get(Channel.Y)).Min, 0, 1e-6);    // never shrinks what the axis shows
        Approx(((LinearScale)scales.Get(Channel.Y)).Max, 24, 1e-6);   // 20 + 50% of (20 - 12)

        ScaleContributionHelper.ContributeRange(scales, Channel.Y, 2, 8);    // inside: no change
        Approx(((LinearScale)scales.Get(Channel.Y)).Max, 24, 1e-6);
        ScaleContributionHelper.ContributeRange(scales, Channel.Y, 30, 1);   // inverted: ignored
        Approx(((LinearScale)scales.Get(Channel.Y)).Max, 24, 1e-6);

        var fresh = new ScaleSet();
        ScaleContributionHelper.ContributeRange(fresh, Channel.Y, 5, 15);
        Approx(((LinearScale)fresh.Get(Channel.Y)).Min, 5, 1e-6);
        Approx(((LinearScale)fresh.Get(Channel.Y)).Max, 15, 1e-6);
    }
}
