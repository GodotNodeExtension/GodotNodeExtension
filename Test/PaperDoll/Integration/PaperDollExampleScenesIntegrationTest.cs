using System;
using System.Collections.Generic;
using System.Reflection;
using GdUnit4;
using Godot;
using GodotNodeExtension.Component.PaperDoll;
using GodotNodeExtension.Component.PaperDoll.Model;
using GodotNodeExtension.Tests.Support;
using static GdUnit4.Assertions;

namespace GodotNodeExtension.Tests.PaperDoll;

/// <summary>
/// The PaperDoll example page as a test asset: it is the component's public face - what the demo browser
/// shows and what a reader copies - and nothing checked it before.
/// </summary>
/// <remarks>
/// <para>
/// These cases instantiate the real scene and drive the real controls, so they cover the whole chain
/// the unit suites deliberately split apart: asset file, built model, resolved outfit, simulated
/// geometry, and the click-to-slot mapping a player actually uses. A unit suite can pin each link down
/// and still miss that the page never called the next one.
/// </para>
/// <para>
/// The scene runs without a rendering device here. The doll's pixels are not what these cases check -
/// <see cref="CharacterRendererTest"/> does that against a CPU bitmap - so a headless run loses nothing
/// that matters.
/// </para>
/// </remarks>
[TestSuite]
[RequireGodotRuntime]
public class PaperDollExampleScenesIntegrationTest
{
    private const string Directory = "res://Test/PaperDoll/Fixtures/Legacy";
    private const string SampleAsset = "res://Test/PaperDoll/Fixtures/Legacy/Assets/sample_doll.json";
    private const string SampleWardrobe = "res://Test/PaperDoll/Fixtures/Legacy/Assets/sample_wardrobe.json";

    /// <summary>A point inside the sample doll's head polygon.</summary>
    private static readonly Vec2 HeadPoint = new(500f, 590f);

    // ───────────────────────── harness ─────────────────────────

    /// <summary>Example files in the component's example directory that end in <paramref name="extension"/>.</summary>
    private static List<string> FilesEndingWith(string extension)
    {
        var files = new List<string>();
        using var dir = DirAccess.Open(Directory);
        if (dir is null)
        {
            return files;
        }

        foreach (string file in dir.GetFiles())
        {
            if (file.EndsWith(extension, StringComparison.OrdinalIgnoreCase))
            {
                files.Add(file);
            }
        }

        files.Sort(StringComparer.Ordinal);
        return files;
    }

    /// <summary>Every descendant of <paramref name="node"/>, including internal children, depth first.</summary>
    private static List<Node> Descendants(Node node)
    {
        var result = new List<Node>();
        foreach (var child in node.GetChildren(includeInternal: true))
        {
            result.Add(child);
            result.AddRange(Descendants(child));
        }

        return result;
    }

    /// <summary>Run one frame of every script in the instance, the way the engine would.</summary>
    private static void PumpScene(Node instance, int frames)
    {
        var nodes = new List<Node> { instance };
        nodes.AddRange(Descendants(instance));

        for (var frame = 0; frame < frames; frame++)
        {
            foreach (var node in nodes)
            {
                if (node.IsInsideTree())
                {
                    node._Process(0.016);
                }
            }
        }
    }

    /// <summary>Exported properties of <paramref name="type"/> whose type is a node (the ones a scene wires).</summary>
    private static IEnumerable<PropertyInfo> ExportedNodeProperties(Type type)
    {
        foreach (var property in type.GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            if (property.GetCustomAttribute<ExportAttribute>() is null)
            {
                continue;
            }

            if (typeof(Node).IsAssignableFrom(property.PropertyType))
            {
                yield return property;
            }
        }
    }

    /// <summary>Instantiates the example page, adds it to the live tree and pumps it, then cleans up.</summary>
    /// <param name="scene">The scene file name inside the example directory.</param>
    /// <param name="action">Runs against the instantiated page.</param>
    private static void WithScene(string scene, Action<Node> action)
    {
        var packed = GD.Load<PackedScene>($"{Directory}/{scene}");
        AssertThat(packed is not null).IsTrue();

        var root = ((SceneTree)Engine.GetMainLoop()).Root;
        var instance = packed!.Instantiate();
        try
        {
            root.AddChild(instance);
            PumpScene(instance, 3);
            action(instance);
        }
        finally
        {
            instance.GetParent()?.RemoveChild(instance);
            instance.Free();
        }
    }

    /// <summary>The first descendant of <paramref name="parent"/> of type <typeparamref name="T"/>.</summary>
    private static T? FirstOfType<T>(Node parent)
        where T : Node
    {
        foreach (var node in Descendants(parent))
        {
            if (node is T match)
            {
                return match;
            }
        }

        return null;
    }

    /// <summary>Finds a node by name, which is how the scene names the containers the page fills.</summary>
    /// <remarks>
    /// Looked up by name rather than by type because several controls here are subclasses of one another:
    /// a first-of-type search for a <see cref="Button"/> would find a colour picker, and the case that
    /// presses reset would then press the wrong thing and still pass its other assertions.
    /// </remarks>
    private static Node? FindNamed(Node parent, string name)
    {
        foreach (var node in Descendants(parent))
        {
            if (string.Equals(node.Name.ToString(), name, StringComparison.Ordinal))
            {
                return node;
            }
        }

        return null;
    }

    /// <summary>
    /// How far the drawn geometry has moved from its rest pose, summed over every vertex.
    /// </summary>
    /// <remarks>
    /// Measured against the rest positions rather than as a checksum of the deformed coordinates. A
    /// linear checksum is blind to the shapes this page produces: widening a symmetric torso moves its
    /// left edge left and its right edge right by the same amount, so the sum cancels and a working
    /// slider reads as "no change". Distance from rest is zero exactly at the rest pose, positive for
    /// any deformation, and cannot cancel.
    /// </remarks>
    private static float TotalDisplacement(CharacterCanvas canvas)
    {
        if (canvas.Resolution is null)
        {
            return 0f;
        }

        var total = 0f;
        foreach (var entry in canvas.Resolution.Entries)
        {
            var mesh = entry.Renderable.Mesh;
            var rest = mesh.Rest;
            var deformed = mesh.Deformed;
            for (var i = 0; i < deformed.Length && i < rest.Length; i++)
            {
                total += deformed[i].DistanceTo(rest[i]);
            }
        }

        return total;
    }

    // ───────────────────────── the page ─────────────────────────

    [TestCase]
    public void EveryExamplePageRunsItsFramesWithItsExportsWired()
    {
        var files = FilesEndingWith(".tscn");
        AssertThat(files.Count).IsGreater(0);

        var log = EngineMessageLog.Attach();
        var problems = new List<string>();
        var root = ((SceneTree)Engine.GetMainLoop()).Root;

        try
        {
            foreach (var file in files)
            {
                var scene = GD.Load<PackedScene>($"{Directory}/{file}");
                if (scene is null)
                {
                    problems.Add($"{file}: could not be loaded");
                    continue;
                }

                Node? instance = null;
                try
                {
                    instance = scene.Instantiate();
                    root.AddChild(instance);
                    PumpScene(instance, 3);

                    // A forgotten connection in the .tscn shows up as a null export, not as a crash:
                    // the demo script reports it and carries on, so it has to be asserted.
                    foreach (var node in Descendants(instance))
                    {
                        foreach (var property in ExportedNodeProperties(node.GetType()))
                        {
                            if (property.GetValue(node) is null)
                            {
                                problems.Add($"{file}: {node.GetType().Name}.{property.Name} is not wired");
                            }
                        }
                    }
                }
                catch (Exception ex)
                {
                    problems.Add($"{file}: {ex.GetType().Name}: {ex.Message}");
                }
                finally
                {
                    if (instance is not null)
                    {
                        instance.GetParent()?.RemoveChild(instance);
                        instance.Free();
                    }
                }
            }

            var errors = log.ErrorsContaining("");
            if (errors.Length > 0)
            {
                var first = new List<string>();
                for (var i = 0; i < errors.Length && i < 5; i++)
                {
                    first.Add(errors[i]);
                }

                problems.Add($"{errors.Length} engine error(s) while running the pages: {string.Join(" | ", first)}");
            }
        }
        finally
        {
            log.Detach();
        }

        GD.Print($"PaperDoll examples: {files.Count} page(s) instantiated and pumped");
        AssertThat(string.Join("; ", problems)).IsEqual("");
    }

    [TestCase]
    public void ThePageLoadsTheSampleAndResolvesAnOutfit()
    {
        WithScene("CharacterCanvasDemo.tscn", page =>
        {
            var canvas = FirstOfType<CharacterCanvas>(page);
            AssertThat(canvas is not null).IsTrue();

            var body = canvas!.Body;
            AssertThat(body is not null).IsTrue();
            AssertThat(body!.Name).IsEqual("PaperDollSample");
            AssertThat(canvas.Issues.Count).IsEqual(0);

            // A doll with nothing equipped still has to draw every body region, or the page opens on an
            // empty rectangle and every later step looks broken. Garment slots contribute nothing yet,
            // so the count that matters is of body slots rather than of all slots.
            var bodySlots = 0;
            foreach (var slot in body!.Slots)
            {
                if (slot.Kind == SlotKind.Body)
                {
                    bodySlots++;
                }
            }

            AssertThat(canvas.Resolution is not null).IsTrue();
            AssertThat(canvas.Resolution!.Entries.Count).IsEqual(bodySlots);
            AssertThat(bodySlots > 0).IsTrue();
            AssertThat(canvas.SurfaceSize.X > 0 && canvas.SurfaceSize.Y > 0).IsTrue();
        });
    }

    [TestCase]
    public void ThePageFitsANarrowWindow()
    {
        // The page has to survive a window far narrower than the project's 1920-wide viewport, because
        // the example browser shows it in a pane beside its own list. A single non-wrapping child is
        // enough to break that: a RichTextLabel with fit_content makes the page's minimum width follow
        // its longest line, so the whole layout is pushed wider than the window and the control panel
        // ends up off-screen - where it looks like an empty panel rather than like an overflow.
        WithScene("CharacterCanvasDemo.tscn", page =>
        {
            var control = (Control)page;
            var minimum = control.GetCombinedMinimumSize();

            AssertThat(minimum.X < 560f)
                .OverrideFailureMessage(
                    $"the page needs at least {minimum.X:F0}px of width, which will not fit a narrow window")
                .IsTrue();

            // The height minimum is expected to be large - the control panel scrolls - so only the width
            // is asserted. This check exists to keep the assertion above from silently passing on a page
            // whose rows failed to build.
            AssertThat(minimum.Y > 0f).IsTrue();
        });
    }

    [TestCase]
    public void ClickingTheDollReportsTheSlotUnderTheCursor()
    {
        WithScene("CharacterCanvasDemo.tscn", page =>
        {
            var canvas = FirstOfType<CharacterCanvas>(page)!;
            var body = canvas.Body!;

            // Map a design-space point into control pixels with the same fit and view the node uses, so
            // this checks that picking inverts the transform the drawing path applied. The basis is the
            // control's size, not the surface's: hit testing happens in the space input arrives in.
            var pixel = canvas.ToControlSpace(HeadPoint);
            var hit = canvas.PickSlot(pixel);

            AssertThat(hit).IsEqual("head");

            // A point outside the doll is a miss rather than a neighbour: the fit centres a 1000x1400
            // design space, so the far corner is empty.
            AssertThat(canvas.PickSlot(new Vector2(1f, 1f))).IsEqual(string.Empty);
        });
    }

    [TestCase]
    public void ZoomingAndPanningKeepTheHitTestInStep()
    {
        // The failure this guards is silent and specific: the doll moves on screen while hit testing
        // keeps using the old transform, so clicks land on whatever happens to be under the *old*
        // position. Nobody notices until they try to select a sleeve while zoomed in.
        WithScene("CharacterCanvasDemo.tscn", page =>
        {
            var canvas = FirstOfType<CharacterCanvas>(page)!;
            var body = canvas.Body!;

            // The layout gives this control a size, but a headless viewport is 64x64 and the exact size
            // is not what this case is about - the zoom maths is. Pinning it keeps the case about the
            // view rather than about whichever container happens to host it.
            canvas.Size = new Vector2(400f, 600f);

            AssertThat(canvas.PickSlot(canvas.ToControlSpace(HeadPoint))).IsEqual("head");

            // Zoom about an off-centre point and pan, then the same design point has to map to a new
            // pixel and still hit the same slot.
            var anchor = new Vector2(canvas.Size.X * 0.7f, canvas.Size.Y * 0.3f);
            var before = canvas.ToDesignSpace(anchor);
            canvas.ZoomAt(anchor, 2.5f);

            // Checked before panning, because panning is *supposed* to move everything: the anchor
            // property belongs to the zoom alone.
            var after = canvas.ToDesignSpace(anchor);
            AssertThat(canvas.ViewScale > 2f).IsTrue();
            AssertThat(canvas.ViewOffset.X < 0f).IsTrue();
            AssertThat(before.DistanceTo(after) < 0.5f)
                .OverrideFailureMessage(
                    $"the point under the cursor moved from {before} to {after} while zooming, so the zoom " +
                    "is not anchored there")
                .IsTrue();

            // Then a drag, which has to move the view by exactly the delta in control pixels.
            var beforePan = canvas.ToControlSpace(HeadPoint);
            canvas.PanBy(new Vector2(-40f, 25f));
            var afterPan = canvas.ToControlSpace(HeadPoint);
            AssertThat(MathF.Abs((afterPan.X - beforePan.X) + 40f) < 0.01f).IsTrue();
            AssertThat(MathF.Abs((afterPan.Y - beforePan.Y) - 25f) < 0.01f).IsTrue();

            var zoomed = canvas.ToControlSpace(HeadPoint);
            AssertThat(canvas.PickSlot(zoomed)).IsEqual("head");

            // And the round trip is still exact, so a click means what it says at any zoom.
            var roundTrip = canvas.ToDesignSpace(zoomed);
            AssertThat(roundTrip.DistanceTo(HeadPoint) < 0.5f)
                .OverrideFailureMessage($"round trip landed at {roundTrip}, not {HeadPoint}")
                .IsTrue();

            canvas.ResetView();
            AssertThat(canvas.ViewScale).IsEqual(1f);
            AssertThat(canvas.ViewOffset).IsEqual(Vector2.Zero);
        });
    }

    [TestCase]
    public void TheDressUpPickersAreBuiltFromTheAssetAndChangeWhatIsDrawn()
    {
        WithScene("CharacterCanvasDemo.tscn", page =>
        {
            var canvas = FirstOfType<CharacterCanvas>(page)!;
            var list = FindNamed(page, "GarmentList");
            AssertThat(list is not null).IsTrue();

            var pickers = new List<OptionButton>();
            foreach (var node in Descendants(list!))
            {
                if (node is OptionButton picker)
                {
                    pickers.Add(picker);
                }
            }

            // One picker per garment slot the asset declares, plus the "(none)" entry in each.
            var garmentSlots = 0;
            foreach (var slot in canvas.Body!.Slots)
            {
                if (slot.Kind == SlotKind.Garment)
                {
                    garmentSlots++;
                }
            }

            AssertThat(pickers.Count).IsEqual(garmentSlots);
            AssertThat(pickers.Count > 0).IsTrue();

            // Choosing the first real item has to reach the resolved outfit, which is what makes the
            // page a dress-up screen rather than a list of names.
            var first = pickers[0];
            AssertThat(first.ItemCount > 1).IsTrue();

            var itemId = first.GetItemText(1);
            var slotName = canvas.Wardrobe.Find(itemId)!.SlotName;
            AssertThat(canvas.Resolution!.ContainsSlot(slotName)).IsFalse();

            first.Selected = 1;
            first.EmitSignal(OptionButton.SignalName.ItemSelected, 1L);
            PumpScene(page, 1);

            AssertThat(canvas.State!.GetEquipped(slotName)).IsEqual(itemId);
            AssertThat(canvas.Resolution!.ContainsSlot(slotName)).IsTrue();

            // Going back to "(none)" removes it again, so a mistake is undoable from the page.
            first.Selected = 0;
            first.EmitSignal(OptionButton.SignalName.ItemSelected, 0L);
            PumpScene(page, 1);

            AssertThat(canvas.Resolution!.ContainsSlot(slotName)).IsFalse();
        });
    }

    [TestCase]
    public void TheShapeAndPoseSlidersReachTheGeometry()
    {
        WithScene("CharacterCanvasDemo.tscn", page =>
        {
            var canvas = FirstOfType<CharacterCanvas>(page)!;
            var body = canvas.Body!;

            var shapeList = FindNamed(page, "ShapeList")!;
            var shapeSlider = FirstOfType<HSlider>(shapeList);
            AssertThat(shapeSlider is not null).IsTrue();

            // Sliders and parameters are paired, so the first slider exists because the asset declared
            // a first parameter - the count is the assertion that the page is not hard-coded.
            var sliderCount = 0;
            foreach (var node in Descendants(shapeList))
            {
                if (node is HSlider)
                {
                    sliderCount++;
                }
            }

            AssertThat(sliderCount).IsEqual(body.BodyParams.Definitions.Count);

            var before = TotalDisplacement(canvas);
            shapeSlider!.Value = shapeSlider.MaxValue;
            shapeSlider.EmitSignal(Godot.Range.SignalName.ValueChanged, shapeSlider.MaxValue);
            PumpScene(page, 1);

            // A slider that moves but leaves the doll identical is the failure this guards: the value
            // reached the control and never reached a bone.
            var afterShape = TotalDisplacement(canvas);
            AssertThat(afterShape > 0.5f)
                .OverrideFailureMessage(
                    $"the doll is only {afterShape:F2} units away from its rest pose after the first shape " +
                    $"slider was dragged to its maximum (was {before:F2}); it should have reshaped it")
                .IsTrue();

            var poseList = FindNamed(page, "PoseList")!;
            var poseSlider = FirstOfType<HSlider>(poseList);
            AssertThat(poseSlider is not null).IsTrue();

            var beforePose = TotalDisplacement(canvas);
            poseSlider!.Value = poseSlider.MaxValue;
            poseSlider.EmitSignal(Godot.Range.SignalName.ValueChanged, poseSlider.MaxValue);
            PumpScene(page, 1);

            var afterPose = TotalDisplacement(canvas);
            AssertThat(afterPose > beforePose + 0.5f)
                .OverrideFailureMessage(
                    $"the first pose slider moved the doll by {afterPose - beforePose:F2} units " +
                    $"({beforePose:F2} -> {afterPose:F2}); it should have posed it")
                .IsTrue();
        });
    }

    [TestCase]
    public void TheResetButtonReturnsTheDollToItsDefaults()
    {
        WithScene("CharacterCanvasDemo.tscn", page =>
        {
            var canvas = FirstOfType<CharacterCanvas>(page)!;
            var body = canvas.Body!;

            // At rest the doll has to be exactly at its rest pose; every later assertion in this case is
            // about how far a slider takes it away from here.
            AssertThat(TotalDisplacement(canvas) < 1e-2f)
                .OverrideFailureMessage("the doll is not at its rest pose before any slider was touched")
                .IsTrue();

            var slider = FirstOfType<HSlider>(FindNamed(page, "ShapeList")!)!;
            slider.Value = slider.MaxValue;
            slider.EmitSignal(Godot.Range.SignalName.ValueChanged, slider.MaxValue);
            PumpScene(page, 1);

            var changed = TotalDisplacement(canvas);
            AssertThat(changed > 0.5f)
                .OverrideFailureMessage($"the shape slider left the doll {changed:F2} units from rest")
                .IsTrue();

            var button = FindNamed(page, "ResetButton") as Button;
            AssertThat(button is not null).IsTrue();
            button!.EmitSignal(BaseButton.SignalName.Pressed);
            PumpScene(page, 1);

            foreach (var definition in body.BodyParams.Definitions)
            {
                AssertThat(body.BodyParams.Get(definition.Name)).IsEqual(definition.Default);
            }

            var restored = TotalDisplacement(canvas);
            AssertThat(restored < 1e-2f)
                .OverrideFailureMessage(
                    $"after reset the doll is {restored:F2} units away from its rest pose (it was " +
                    $"{changed:F2} before the reset)")
                .IsTrue();
        });
    }

    [TestCase]
    public void OnePoseSliderBendsBothKnees()
    {
        // The failure this guards is visible only when posing: a mirrored pair whose limits are not each
        // other's negation accepts the driver's angle on one side and clamps it on the other, so one
        // shin swings and the other stays straight. The page drives a pair from one slider, which is
        // exactly the situation that exposes it.
        WithScene("CharacterCanvasDemo.tscn", page =>
        {
            var canvas = FirstOfType<CharacterCanvas>(page)!;
            var body = canvas.Body!;

            HSlider? kneeSlider = null;
            var poseList = FindNamed(page, "PoseList")!;
            foreach (var row in poseList.GetChildren())
            {
                var caption = row.GetChildOrNull<Label>(0);
                var slider = row.GetChildOrNull<HSlider>(1);
                if (caption is null || slider is null)
                {
                    continue;
                }

                if (caption.Text.StartsWith("knee.L", StringComparison.Ordinal))
                {
                    kneeSlider = slider;
                }
            }

            AssertThat(kneeSlider is not null)
                .OverrideFailureMessage("the pose panel offers no slider for the knee pair")
                .IsTrue();

            // The legs are hidden while a skirt is equipped, but they are still solved, so their
            // geometry is the honest thing to measure.
            var leftBefore = MeanPosition(body.FindRenderable("leg.L.A")!.Mesh);
            var rightBefore = MeanPosition(body.FindRenderable("leg.R.A")!.Mesh);

            kneeSlider!.Value = kneeSlider.MinValue;
            kneeSlider.EmitSignal(Godot.Range.SignalName.ValueChanged, kneeSlider.MinValue);
            PumpScene(page, 1);

            var leftMoved = MeanPosition(body.FindRenderable("leg.L.A")!.Mesh).DistanceTo(leftBefore);
            var rightMoved = MeanPosition(body.FindRenderable("leg.R.A")!.Mesh).DistanceTo(rightBefore);

            AssertThat(leftMoved > 10f)
                .OverrideFailureMessage($"the driven knee moved {leftMoved:F1} units")
                .IsTrue();
            AssertThat(rightMoved > 10f)
                .OverrideFailureMessage(
                    $"the mirrored knee only moved {rightMoved:F1} units while the driven one moved " +
                    $"{leftMoved:F1}: if its limits are not the negation of the pair's, the angle the " +
                    "slider sends is clamped away and that limb never bends")
                .IsTrue();

            // Mirrored rather than copied: the two feet have to swing to opposite sides of the body.
            // Copying the same angle to both sides is the other way to get a pair wrong, and it looks
            // like a limp rather than like a clamp.
            var leftDeltaX = MeanPosition(body.FindRenderable("leg.L.A")!.Mesh).X - leftBefore.X;
            var rightDeltaX = MeanPosition(body.FindRenderable("leg.R.A")!.Mesh).X - rightBefore.X;
            AssertThat(leftDeltaX > 5f && rightDeltaX < -5f)
                .OverrideFailureMessage(
                    $"the knees swung to the same side (left {leftDeltaX:+0.0;-0.0}, " +
                    $"right {rightDeltaX:+0.0;-0.0}); they should be mirror images")
                .IsTrue();
        });
    }

    /// <summary>The mean of a mesh's solved vertices, which is independent of its vertex order.</summary>
    /// <remarks>
    /// Used instead of one chosen vertex because the two legs list their outlines in different orders -
    /// index 4 is the left foot and the right shin's left edge - so comparing "the same" index would
    /// compare two different parts of the figure.
    /// </remarks>
    private static Vec2 MeanPosition(SkinnedMesh mesh)
    {
        var sum = Vec2.Zero;
        var count = 0;
        foreach (var point in mesh.Deformed)
        {
            sum += point;
            count++;
        }

        return count == 0 ? Vec2.Zero : new Vec2(sum.X / count, sum.Y / count);
    }

    // ───────────────────────── example bookkeeping ─────────────────────────

    [TestCase]
    public void EveryExamplePageIsListedInDemosJson()
    {
        using var handle = FileAccess.Open($"{Directory}/demos.json", FileAccess.ModeFlags.Read);
        AssertThat(handle is not null).IsTrue();

        var json = new Json();
        AssertThat(json.Parse(handle!.GetAsText()) == Error.Ok).IsTrue();

        var listed = new List<string>();
        if (json.Data.VariantType == Variant.Type.Dictionary
            && json.Data.AsGodotDictionary()["demos"].VariantType == Variant.Type.Array)
        {
            foreach (Variant entry in json.Data.AsGodotDictionary()["demos"].AsGodotArray())
            {
                if (entry.VariantType != Variant.Type.Dictionary)
                {
                    continue;
                }

                var scene = entry.AsGodotDictionary()["scene"].AsString();
                if (scene.Length > 0)
                {
                    listed.Add(scene);
                }
            }
        }

        var problems = new List<string>();
        foreach (var file in FilesEndingWith(".tscn"))
        {
            if (!listed.Contains(file))
            {
                problems.Add($"{file} is not listed in demos.json");
            }
        }

        foreach (var scene in listed)
        {
            if (!FileAccess.FileExists($"{Directory}/{scene}"))
            {
                problems.Add($"demos.json lists the missing {scene}");
            }
        }

        AssertThat(string.Join("; ", problems)).IsEqual("");
    }

    [TestCase]
    public void ThePageLoadsABodyAndAWardrobeFromSeparateFiles()
    {
        // The scenario this guards is a moved or renamed asset: the page would then open on an empty
        // canvas and report nothing, because a missing file is a warning on the node and not a crash.
        AssertThat(FileAccess.FileExists(SampleAsset)).IsTrue();
        AssertThat(FileAccess.FileExists(SampleWardrobe)).IsTrue();

        WithScene("CharacterCanvasDemo.tscn", page =>
        {
            var canvas = FirstOfType<CharacterCanvas>(page)!;
            AssertThat(canvas.BodyAssetPaths.Count).IsEqual(1);
            AssertThat(canvas.BodyAssetPaths[0]).IsEqual(SampleAsset);
            AssertThat(canvas.WardrobeAssetPaths.Count).IsEqual(1);
            AssertThat(canvas.WardrobeAssetPaths[0]).IsEqual(SampleWardrobe);

            // The body file carries no items and the wardrobe file carries no body, so the two halves
            // together are what makes a wearable doll.
            AssertThat(canvas.Wardrobe.All.Count).IsEqual(6);
            AssertThat(canvas.Issues.Count).IsEqual(0);
        });
    }

    [TestCase]
    public void SwappingTheBaseBodyKeepsTheOutfitOn()
    {
        // The component's central claim, driven the way a player would: change the body, keep the
        // clothes. It only works because the wardrobe names slots rather than one body's art, so this
        // case fails loudly if a future body file renames a garment slot.
        WithScene("CharacterCanvasDemo.tscn", page =>
        {
            var canvas = FirstOfType<CharacterCanvas>(page)!;
            var bodyOption = FindNamed(page, "BodyOption") as OptionButton;
            AssertThat(bodyOption is not null).IsTrue();

            // The picker is populated from the asset directory, so every shipped body has to be
            // offered - a hard-coded list here would hide a body that stopped loading. The count is
            // therefore not pinned: the directory gains a body whenever the project gains one.
            AssertThat(bodyOption!.ItemCount >= 2).IsTrue();

            var other = -1;
            for (var i = 0; i < bodyOption.ItemCount; i++)
            {
                if (string.Equals(bodyOption.GetItemText(i), "PaperDollChibiSample", StringComparison.Ordinal))
                {
                    other = i;
                }
            }

            AssertThat(other >= 0).IsTrue();
            AssertThat(canvas.Body!.Name).IsEqual("PaperDollSample");

            // Dress the doll, then change its body under the clothes.
            var list = FindNamed(page, "GarmentList")!;
            var picker = FirstOfType<OptionButton>(list)!;
            var itemId = picker.GetItemText(1);
            var slotName = canvas.Wardrobe.Find(itemId)!.SlotName;

            picker.Selected = 1;
            picker.EmitSignal(OptionButton.SignalName.ItemSelected, 1L);
            PumpScene(page, 1);
            AssertThat(canvas.State!.GetEquipped(slotName)).IsEqual(itemId);

            bodyOption.Selected = other;
            bodyOption.EmitSignal(OptionButton.SignalName.ItemSelected, (long)other);
            PumpScene(page, 1);

            AssertThat(canvas.Body!.Name).IsEqual("PaperDollChibiSample");

            // The clothes came with it: the same item is equipped, the same slot survives into the
            // resolved list, and it binds exactly against the new skeleton.
            AssertThat(canvas.State!.GetEquipped(slotName)).IsEqual(itemId);
            AssertThat(canvas.Resolution!.ContainsSlot(slotName)).IsTrue();
            AssertThat(canvas.Resolution!.Find(itemId) is not null).IsTrue();

            var item = canvas.Wardrobe.Find(itemId)!;
            AssertThat(item.Mesh.RestDeformError(canvas.Body.Skeleton) < 1e-2f).IsTrue();

            // The panel was rebuilt for the new body rather than left describing the old one: the
            // rebuilt picker still shows the worn item, which only holds if it was repopulated.
            var rebuilt = FirstOfType<OptionButton>(FindNamed(page, "GarmentList")!)!;
            AssertThat(rebuilt.ItemCount).IsEqual(canvas.ItemsFor(slotName).Count + 1);
            AssertThat(rebuilt.Selected).IsEqual(1);
        });
    }
}
