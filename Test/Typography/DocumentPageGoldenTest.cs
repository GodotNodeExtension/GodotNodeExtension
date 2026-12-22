namespace GodotNodeExtension.Tests.Typography;

using System.Threading.Tasks;
using GdUnit4;
using Godot;
using GodotNodeExtension.Example.Typography;
using static GdUnit4.Assertions;

/// <summary>Pixel regression for a generated document page: body, shared bands, rules and page labels.</summary>
[TestSuite]
[RequireGodotRuntime]
public class DocumentPageGoldenTest
{
    private const string BaselinePath = "res://Test/Typography/golden/document-page-render.png";
    private const float ChannelTolerance = 4f / 255f;
    private const float MaxDifferingRatio = 0.01f;

    [TestCase]
    public async Task GeneratedDocumentPageMatchesTheRecordedRender()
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
            var canvas = new DocumentPageCanvas
            {
                PageWidth = 1000f,
                PageHeight = 1200f,
                Columns = 2,
                ParagraphLimit = 4,
                Size = viewport.Size,
            };
            viewport.AddChild(canvas);

            for (int frame = 0; frame < 4; frame++)
                await tree.ToSignal(tree, SceneTree.SignalName.ProcessFrame);

            RenderingServer.ForceDraw(false);
            Image rendered = viewport.GetTexture().GetImage();
            AssertThat(rendered).IsNotNull();

            string absolute = ProjectSettings.GlobalizePath(BaselinePath);
            if (!System.IO.File.Exists(absolute))
            {
                rendered.SavePng(absolute);
                AssertThat(true).OverrideFailureMessage(
                    $"recorded the missing document-page baseline at {absolute}").IsTrue();
                return;
            }

            Image baseline = Image.LoadFromFile(absolute);
            AssertThat(rendered.GetWidth()).IsEqual(baseline.GetWidth());
            AssertThat(rendered.GetHeight()).IsEqual(baseline.GetHeight());

            (float ratio, float maxDelta) = Compare(baseline, rendered);
            AssertThat(ratio <= MaxDifferingRatio && maxDelta <= ChannelTolerance)
                .OverrideFailureMessage(
                    $"document page rendering differs from its baseline: {ratio:P2} of pixels, "
                    + $"largest channel difference {maxDelta * 255f:F0}/255")
                .IsTrue();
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
