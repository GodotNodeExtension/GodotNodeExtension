using System.Collections.Generic;
using GdUnit4;
using Godot;
using GodotNodeExtension.Component.PaperDoll;
using static GdUnit4.Assertions;
using FileAccess = Godot.FileAccess;

namespace GodotNodeExtension.Tests.PaperDoll;

/// <summary>
/// The public PaperDoll example is the project-owned male reference, with its own body and wardrobe,
/// and exposes only controls that can actually change that asset.
/// </summary>
[TestSuite]
[RequireGodotRuntime]
public class MaleReferenceDemoIntegrationTest
{
    private const string Directory = "res://Example/PaperDoll";

    [TestCase]
    public void PublicDemoUsesTheBareMaleReferenceWithoutWardrobeControls()
    {
        var packed = GD.Load<PackedScene>($"{Directory}/MaleReferenceDemo.tscn");
        AssertThat(packed is not null).IsTrue();
        var page = packed!.Instantiate();
        var root = ((SceneTree)Engine.GetMainLoop()).Root;
        root.AddChild(page);
        try
        {
            var canvas = FindFirst<CharacterCanvas>(page);
            AssertThat(canvas is not null).IsTrue();
            AssertThat(canvas!.Body is not null).IsTrue();
            AssertThat(canvas.Body!.Name).IsEqual("StudioMaleReference");
            AssertThat(canvas.Issues.Count).IsEqual(0);
            AssertThat(canvas.Wardrobe.All.Count).IsEqual(0);
            AssertThat(canvas.BodyAssetPaths[0]).IsEqual($"{Directory}/Assets/Male/male_reference.json");
            AssertThat(canvas.WardrobeAssetPaths.Count).IsEqual(0);
            AssertThat(FileAccess.FileExists($"{Directory}/Assets/Male/male_wardrobe.json")).IsFalse();

            var sliders = Descendants<HSlider>(page.FindChild("ShapeList", true, false)!);
            AssertThat(sliders.Count).IsEqual(3);
            var ranges = new List<(float Min, float Max)>();
            foreach (var slider in sliders)
            {
                ranges.Add(((float)slider.MinValue, (float)slider.MaxValue));
            }

            AssertThat(ranges).Contains((0.88f, 1.06f));
            AssertThat(ranges).Contains((0.86f, 1.14f));
            AssertThat(ranges).Contains((0.82f, 1.18f));

            // The male reference has no multi-variant exclusive body slots, so the panel must not
            // advertise a body-part picker whose selection the resolver would ignore.
            var variantList = page.FindChild("VariantList", true, false)!;
            AssertThat(Descendants<OptionButton>(variantList).Count).IsEqual(0);
            var garmentList = page.FindChild("GarmentList", true, false)!;
            AssertThat(Descendants<OptionButton>(garmentList).Count).IsEqual(0);
            AssertThat(((Control)page).GetCombinedMinimumSize().X < 560f).IsTrue();
        }
        finally
        {
            root.RemoveChild(page);
            page.Free();
        }
    }

    [TestCase]
    public void PublicDemosJsonListsOnlyTheMaleReference()
    {
        using var handle = FileAccess.Open($"{Directory}/demos.json", FileAccess.ModeFlags.Read);
        AssertThat(handle is not null).IsTrue();
        var text = handle!.GetAsText();
        AssertThat(text.Contains("MaleReferenceDemo.tscn")).IsTrue();
        AssertThat(text.Contains("CharacterCanvasDemo")).IsFalse();
        AssertThat(text.Contains("kisekae")).IsFalse();
    }

    private static T? FindFirst<T>(Node node) where T : Node
    {
        if (node is T match)
        {
            return match;
        }

        foreach (var child in node.GetChildren())
        {
            var found = FindFirst<T>(child);
            if (found is not null)
            {
                return found;
            }
        }

        return null;
    }

    private static List<T> Descendants<T>(Node node) where T : Node
    {
        var result = new List<T>();
        foreach (var child in node.GetChildren())
        {
            if (child is T match)
            {
                result.Add(match);
            }

            result.AddRange(Descendants<T>(child));
        }

        return result;
    }
}
