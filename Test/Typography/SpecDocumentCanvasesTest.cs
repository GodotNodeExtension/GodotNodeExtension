namespace GodotNodeExtension.Tests.Typography;

using System.Threading.Tasks;
using GdUnit4;
using Godot;
using GodotNodeExtension.Example.Typography;
using static GdUnit4.Assertions;

/// <summary>
/// The language-specification demos are complete self-explanatory flow documents, not flat sample fragments:
/// each one must construct one continuous document without page furniture or page numbers.
/// </summary>
[TestSuite]
[RequireGodotRuntime]
public class SpecDocumentCanvasesTest
{
    private static readonly string[] Scenes =
    [
        "SpecChineseSimplifiedDemo",
        "SpecChineseTraditionalDemo",
        "SpecJapaneseDemo",
        "SpecKoreanDemo",
        "SpecEnglishDemo",
        "SpecRightToLeftDemo",
    ];

    [TestCase]
    public async Task EveryLanguageSpecDocumentBuildsAFlow()
    {
        var tree = (SceneTree)Engine.GetMainLoop();
        var viewport = new SubViewport
        {
            Size = new Vector2I(1080, 720),
            RenderTargetUpdateMode = SubViewport.UpdateMode.Always,
            TransparentBg = false,
        };
        tree.Root.AddChild(viewport);

        try
        {
            foreach (string sceneName in Scenes)
            {
                PackedScene packed = ResourceLoader.Load<PackedScene>(
                    $"res://Example/Typography/{sceneName}.tscn");
                AssertThat(packed).IsNotNull();
                Node scene = packed.Instantiate();
                if (scene is Control root)
                    root.Size = viewport.Size;
                viewport.AddChild(scene);

                await tree.ToSignal(tree, SceneTree.SignalName.ProcessFrame);
                await tree.ToSignal(tree, SceneTree.SignalName.ProcessFrame);

                var canvas = scene.FindChild("Pages", recursive: true, owned: false) as DocumentPageCanvas;
                AssertThat(canvas).IsNotNull();
                AssertThat(canvas!.SpecSample).IsGreaterEqual(0);
                AssertThat(canvas.PageCount).IsEqual(1);
                AssertThat(canvas.Document!.Pages[0].Regions.Count).IsGreater(0);
                AssertThat(canvas.Document.Pages[0].Header).IsNull();
                AssertThat(canvas.Document.Pages[0].Footer).IsNull();

                var overlay = scene.FindChild("Overlay", recursive: true, owned: false) as CheckBox;
                AssertThat(overlay).IsNotNull();
                overlay!.ButtonPressed = true;
                await tree.ToSignal(tree, SceneTree.SignalName.ProcessFrame);
                AssertThat(canvas.DebugOverlay).IsTrue();

                scene.QueueFree();
                await tree.ToSignal(tree, SceneTree.SignalName.ProcessFrame);
            }
        }
        finally
        {
            viewport.QueueFree();
            await tree.ToSignal(tree, SceneTree.SignalName.ProcessFrame);
        }
    }
}
