namespace GodotNodeExtension.Tests.Typography;

using System.Threading.Tasks;
using GdUnit4;
using Godot;
using GodotNodeExtension.Component.Typography.Core;
using GodotNodeExtension.Component.Typography.Core.Model;
using GodotNodeExtension.Example.Typography;
using static GdUnit4.Assertions;

/// <summary>
/// The generated-page gallery applies each region's origin and draws whole pages. The page-card example has its
/// own scene tests; the language specification demos use the same page-card renderer.
/// </summary>
[TestSuite]
[RequireGodotRuntime]
public class DocumentPageCanvasTest
{
    [TestCase]
    public void TheBookTextSplitsIntoChaptersBeforeLayout()
    {
        string text = FileAccess.GetFileAsString(
            "res://Example/Typography/Data/journey-to-the-west.txt");
        var chapters = BookTextLoader.Parse(text);

        AssertThat(chapters.Count).IsEqual(3);
        AssertThat(chapters[0].Title).Contains("第一回");
        AssertThat(chapters[0].Paragraphs.Count).IsGreater(10);
        AssertThat(chapters[1].Title).Contains("第二回");
        AssertThat(chapters[2].Title).Contains("第三回");
    }

    [TestCase]
    public async Task TheMinimalDocumentModelDemoHasOnePage()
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
            var packed = ResourceLoader.Load<PackedScene>(
                "res://Example/Typography/DocumentModelDemo.tscn");

            AssertThat(packed).IsNotNull();
            Node scene = packed.Instantiate();

            if (scene is Control root)
                root.Size = viewport.Size;

            viewport.AddChild(scene);
            await tree.ToSignal(tree, SceneTree.SignalName.ProcessFrame);
            await tree.ToSignal(tree, SceneTree.SignalName.ProcessFrame);

            var canvas = scene.FindChild("Pages", recursive: true, owned: false) as DocumentPageCanvas;

            AssertThat(canvas).IsNotNull();
            AssertThat(canvas!.PageCount).IsEqual(1);
            AssertThat(canvas.Document!.Pages[0].Regions.Count).IsEqual(1);
        }
        finally
        {
            viewport.QueueFree();
            await tree.ToSignal(tree, SceneTree.SignalName.ProcessFrame);
        }
    }

    [TestCase]
    public async Task TheVerticalGalleryFillsItsPageBody()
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
            var packed = ResourceLoader.Load<PackedScene>(
                "res://Example/Typography/DocumentVerticalPagesDemo.tscn");

            AssertThat(packed).IsNotNull();
            Node scene = packed.Instantiate();

            if (scene is Control root)
                root.Size = viewport.Size;

            viewport.AddChild(scene);
            await tree.ToSignal(tree, SceneTree.SignalName.ProcessFrame);
            await tree.ToSignal(tree, SceneTree.SignalName.ProcessFrame);

            var canvas = scene.FindChild("Pages", recursive: true, owned: false) as DocumentPageCanvas;
            AssertThat(canvas).IsNotNull();
            AssertThat(canvas!.PageCount).IsGreater(0);

            TypographyPageLayout page = canvas.Document!.Pages[0];
            AssertThat(page.Regions.Count).IsEqual(1);
            AssertThat(page.Regions[0].Lines.Count).IsGreater(1);
            AssertThat(page.Regions[0].Origin.X).IsEqual(856f);

            float minX = float.MaxValue;
            float maxX = float.MinValue;
            foreach (LayoutLine line in page.Regions[0].Lines)
            {
                foreach (LayoutElement element in line.Elements)
                {
                    minX = Mathf.Min(minX, element.Position.X);
                    maxX = Mathf.Max(maxX, element.Position.X);
                }
            }

            AssertThat(maxX - minX).IsGreater(100f);
        }
        finally
        {
            viewport.QueueFree();
            await tree.ToSignal(tree, SceneTree.SignalName.ProcessFrame);
        }
    }

    [TestCase]
    public async Task TheBookGalleryKeepsCoverAndBackCoverOutOfNumbering()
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
            var packed = ResourceLoader.Load<PackedScene>(
                "res://Example/Typography/BookStructureDemo.tscn");

            AssertThat(packed).IsNotNull();
            Node scene = packed.Instantiate();

            if (scene is Control root)
                root.Size = viewport.Size;

            viewport.AddChild(scene);
            await tree.ToSignal(tree, SceneTree.SignalName.ProcessFrame);
            await tree.ToSignal(tree, SceneTree.SignalName.ProcessFrame);

            var canvas = scene.FindChild("Pages", recursive: true, owned: false) as DocumentPageCanvas;

            AssertThat(canvas).IsNotNull();
            AssertThat(canvas!.Document).IsNotNull();
            AssertThat(canvas.Document!.Pages[0].SectionTitle).IsEqual("封面");
            AssertThat(canvas.Document.Pages[0].PageLabel).IsNull();
            AssertThat(canvas.Document.Pages[^1].SectionTitle).IsEqual("封底");
            AssertThat(canvas.Document.Pages[^1].PageLabel).IsNull();
            AssertThat(canvas.Document.Pages[1].PageLabel).IsEqual("1");
        }
        finally
        {
            viewport.QueueFree();
            await tree.ToSignal(tree, SceneTree.SignalName.ProcessFrame);
        }
    }

    [TestCase]
    public async Task TheTocGalleryInsertsAHostSection()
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
            var packed = ResourceLoader.Load<PackedScene>(
                "res://Example/Typography/DocumentTocDemo.tscn");

            AssertThat(packed).IsNotNull();
            Node scene = packed.Instantiate();

            if (scene is Control root)
                root.Size = viewport.Size;

            viewport.AddChild(scene);
            await tree.ToSignal(tree, SceneTree.SignalName.ProcessFrame);
            await tree.ToSignal(tree, SceneTree.SignalName.ProcessFrame);

            var canvas = scene.FindChild("Pages", recursive: true, owned: false) as DocumentPageCanvas;

            AssertThat(canvas).IsNotNull();
            AssertThat(canvas!.Document).IsNotNull();
            AssertThat(canvas.Document!.Headings.Count).IsGreater(0);
            AssertThat(canvas.Document.Pages.Exists(p => p.SectionTitle == "目录")).IsTrue();

            TypographyHeading heading = canvas.Document.Headings[0];
            AssertThat(heading.PageLabel)
                .IsEqual(canvas.Document.Pages[heading.PageIndex].PageLabel ?? string.Empty);
        }
        finally
        {
            viewport.QueueFree();
            await tree.ToSignal(tree, SceneTree.SignalName.ProcessFrame);
        }
    }

    [TestCase]
    public async Task TheDocumentPageGalleryBuildsPages()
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
            var packed = ResourceLoader.Load<PackedScene>(
                "res://Example/Typography/DocumentPagesDemo.tscn");

            AssertThat(packed).IsNotNull();
            Node scene = packed.Instantiate();

            if (scene is Control root)
                root.Size = viewport.Size;

            viewport.AddChild(scene);
            await tree.ToSignal(tree, SceneTree.SignalName.ProcessFrame);
            await tree.ToSignal(tree, SceneTree.SignalName.ProcessFrame);

            var canvas = scene.FindChild("Pages", recursive: true, owned: false) as DocumentPageCanvas;

            AssertThat(canvas).IsNotNull();
            AssertThat(canvas!.PageCount).IsGreater(0);
            AssertThat(canvas._GetMinimumSize().X).IsGreater(0);
        }
        finally
        {
            viewport.QueueFree();
            await tree.ToSignal(tree, SceneTree.SignalName.ProcessFrame);
        }
    }
}
