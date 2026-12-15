namespace GodotNodeExtension.Tests.GodotChart.Support;

using System;
using Godot;
using static GdUnit4.Assertions;

/// <summary>
/// Assertion helpers the GodotChart suites share. Exception capture is unified here:
/// <see cref="Throws{TException}"/> returns the exception, so a case asserts it is non-null instead of keeping
/// a private helper with the opposite "did it throw" boolean meaning. Numeric approximation is unified as well:
/// <see cref="Approx"/> asserts, while <see cref="IsApprox"/> returns the comparison for expression contexts;
/// suite-specific tolerances are passed explicitly at each call site.
/// </summary>
public static class Asserts
{
    /// <summary>Assert that two numbers are within <paramref name="eps"/> of each other.</summary>
    public static void Approx(double actual, double expected, double eps = 1e-9)
        => AssertThat(Math.Abs(actual - expected) <= eps).IsTrue();

    /// <summary>Whether two numbers are within <paramref name="eps"/> of each other.</summary>
    public static bool IsApprox(double actual, double expected, double eps = 1e-6)
        => Math.Abs(actual - expected) <= eps;

    /// <summary>
    /// Assert that two numbers are either within an absolute <paramref name="eps"/> or within the same
    /// relative fraction of the expected value (used by the zoom/pan rounding checks).
    /// </summary>
    public static void ApproxRelative(double actual, double expected, double eps = 1e-9)
        => AssertThat(Math.Abs(actual - expected) <= eps
                      || Math.Abs(actual - expected) <= Math.Abs(expected) * eps).IsTrue();

    /// <summary>
    /// The running <see cref="SceneTree"/>, asserted rather than returned as a condition. A case that needs one
    /// cannot run without it, and a case that returns early asserts nothing while the runner still counts it as
    /// passed - a green suite that covered nothing. The guard fails the case loudly instead (AGENTS.md §5.2).
    /// </summary>
    public static SceneTree RequireSceneTree()
    {
        AssertThat(Engine.GetMainLoop() is SceneTree).IsTrue();
        return (SceneTree)Engine.GetMainLoop();
    }

    /// <summary>
    /// Run <paramref name="action"/> and hand back the exception it threw, or null when it did not throw.
    /// A <i>different</i> exception type propagates on purpose: that is a failure, not an expected throw.
    /// </summary>
    public static TException? Throws<TException>(Action action) where TException : Exception
    {
        try
        {
            action();
            return null;
        }
        catch (TException expected)
        {
            return expected;
        }
    }
}
