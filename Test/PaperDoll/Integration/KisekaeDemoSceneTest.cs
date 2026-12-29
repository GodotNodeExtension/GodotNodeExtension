using GdUnit4;
using Godot;
using GodotNodeExtension.Component.PaperDoll;
using GodotNodeExtension.Component.PaperDoll.Assets;
using static GdUnit4.Assertions;
using FileAccess = Godot.FileAccess;

namespace GodotNodeExtension.Tests.PaperDoll;

/// <summary>
/// The test fixture that opens on the raw imported kisekae body.
/// </summary>
/// <remarks>
/// This fixture lives under Test rather than Example because the raw import is not a complete human yet:
/// it keeps the extracted contours but has not reconstructed the original's masks and conditional parts.
/// The public example must not present that raw data as a finished doll while the geometry is being fixed.
/// </remarks>
[TestSuite]
[RequireGodotRuntime]
public class KisekaeDemoSceneTest
{
    private const string ScenePath = "res://Test/PaperDoll/Fixtures/KisekaeRawBody.tscn";
    private const string BodyPath = "res://Test/PaperDoll/Fixtures/kisekae_body.json";

    [TestCase]
    public void ThePageIsConfiguredForTheImportedBody()
    {
        AssertThat(FileAccess.FileExists(ScenePath)).IsTrue();
        AssertThat(FileAccess.FileExists(BodyPath)).IsTrue();

        var scene = GD.Load<PackedScene>(ScenePath);
        AssertThat(scene is not null).IsTrue();

        // Instantiated but not added to the tree: the exported values are readable without it, and this case
        // is about which asset the page is pointed at rather than about it running.
        var page = scene!.Instantiate();
        var canvas = FindCanvas(page);
        AssertThat(canvas is not null)
            .OverrideFailureMessage("the page has no CharacterCanvas")
            .IsTrue();

        AssertThat(canvas!.BodyAssetPaths.Count > 0).IsTrue();
        AssertThat(canvas.BodyAssetPaths[0]).IsEqual(BodyPath);

        // No wardrobe: the component's own sample garments do not fit this raw data set.
        AssertThat(canvas.WardrobeAssetPaths.Count).IsEqual(0);

        page.Free();
    }

    [TestCase]
    public void TheAssetThatPagePointsAtStillLoads()
    {
        // The path being right is not the same as the file being loadable, and a path that stopped loading
        // is exactly the failure this page exists to make visible.
        using var handle = FileAccess.Open(BodyPath, FileAccess.ModeFlags.Read);
        AssertThat(handle is not null).IsTrue();

        var result = PaperDollAssets.LoadMany([handle!.GetAsText()]);
        AssertThat(result.DescribeIssues()).IsEqual(string.Empty);
        AssertThat(result.Body is not null).IsTrue();
        AssertThat(result.Body!.Name).IsEqual("KisekaeBody");
    }

    private static CharacterCanvas? FindCanvas(Node node)
    {
        foreach (var child in node.GetChildren())
        {
            if (child is CharacterCanvas canvas)
            {
                return canvas;
            }

            var found = FindCanvas(child);
            if (found is not null)
            {
                return found;
            }
        }

        return null;
    }
}
