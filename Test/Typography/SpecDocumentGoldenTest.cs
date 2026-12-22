namespace GodotNodeExtension.Tests.Typography;

using System.Threading.Tasks;
using GdUnit4;
using Godot;
using static GdUnit4.Assertions;

/// <summary>Pixel baselines for the self-explanatory language specification documents.</summary>
[TestSuite]
[RequireGodotRuntime]
public class SpecDocumentGoldenTest
{
    private const float ChannelTolerance = 4f / 255f;
    private const float MaxDifferingRatio = 0.01f;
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
    public async Task EveryLanguageSpecDocumentMatchesItsRenderBaseline()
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
                for (int frame = 0; frame < 3; frame++)
                    await tree.ToSignal(tree, SceneTree.SignalName.ProcessFrame);
                RenderingServer.ForceDraw(false);
                Image rendered = viewport.GetTexture().GetImage();
                AssertThat(rendered).IsNotNull();

                string absolute = ProjectSettings.GlobalizePath(
                    $"res://Test/Typography/golden/{sceneName}.png");
                if (!System.IO.File.Exists(absolute))
                {
                    rendered.SavePng(absolute);
                    scene.QueueFree();
                    await tree.ToSignal(tree, SceneTree.SignalName.ProcessFrame);
                    continue;
                }

                Image baseline = Image.LoadFromFile(absolute);
                (float ratio, float maxDelta) = Compare(baseline, rendered);
                AssertThat(ratio <= MaxDifferingRatio && maxDelta <= ChannelTolerance)
                    .OverrideFailureMessage(
                        $"{sceneName} rendering differs from its baseline: {ratio:P2} of pixels, "
                        + $"largest channel difference {maxDelta * 255f:F0}/255")
                    .IsTrue();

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

    private static (float Ratio, float MaxDelta) Compare(Image baseline, Image rendered)
    {
        int differing = 0;
        float maxDelta = 0f;
        int width = Mathf.Min(baseline.GetWidth(), rendered.GetWidth());
        int height = Mathf.Min(baseline.GetHeight(), rendered.GetHeight());

        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                Color left = baseline.GetPixel(x, y);
                Color right = rendered.GetPixel(x, y);
                float delta = Mathf.Max(Mathf.Abs(left.R - right.R),
                    Mathf.Max(Mathf.Abs(left.G - right.G), Mathf.Abs(left.B - right.B)));
                maxDelta = Mathf.Max(maxDelta, delta);
                if (delta > ChannelTolerance)
                    differing++;
            }
        }

        return (differing / (float)(width * height), maxDelta);
    }
}
