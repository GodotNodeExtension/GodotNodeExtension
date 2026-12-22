namespace GodotNodeExtension.Tests.Typography;

using System;
using GdUnit4;
using Godot;
using GodotNodeExtension.Component.Typography.Core.Model;
using GodotNodeExtension.Component.Typography.Server;
using static GdUnit4.Assertions;

/// <summary>
/// Specification for the layout-handle lifecycle: shutdown invalidates handles, stale requests are rejected,
/// and document requests publish both the document result and the flattened element/line view.
/// </summary>
[TestSuite]
[RequireGodotRuntime]
public class TypographyServerLifecycleTest
{
    [TestCase]
    public void ShutdownInvalidatesHandlesAndRejectsTheirRequests()
    {
        var server = TypographyServer.Instance;
        var stale = server.CreateHandle();
        long acceptedId = server.RequestDocumentLayout(stale, BuildDocument());
        AssertThat(acceptedId > 0).OverrideFailureMessage(
            "a live handle must accept a request").IsTrue();
        AssertThat(server.IsHandleValid(stale)).IsTrue();

        server.Shutdown();

        AssertThat(server.IsHandleValid(stale)).OverrideFailureMessage(
            "a handle from before the shutdown must not be valid").IsFalse();

        long rejectedId = server.RequestDocumentLayout(stale, BuildDocument());
        AssertThat(rejectedId).OverrideFailureMessage(
            "a request on a stale handle must report that nothing was submitted")
            .IsEqual(TypographyServer.NotSubmitted);

        server.EnsureStarted();
        var fresh = server.CreateHandle();
        try
        {
            AssertThat(server.IsHandleValid(fresh)).IsTrue();
            AssertThat(fresh.Generation != stale.Generation).OverrideFailureMessage(
                "the new handle must belong to the new server generation").IsTrue();

            long requestId = server.RequestDocumentLayout(fresh, BuildDocument());
            AssertThat(requestId > 0).IsTrue();
            var result = WaitForResult(server, fresh, requestId);
            AssertThat(result.Error).IsNull();
            AssertThat(result.Elements is { Count: > 0 }).IsTrue();
            AssertThat(result.Document).IsNotNull();
        }
        finally
        {
            server.ReleaseHandle(fresh);
        }
    }

    [TestCase]
    public void ReleasedHandlesAreRejectedAndCounted()
    {
        var server = TypographyServer.Instance;
        var handle = server.CreateHandle();
        server.ReleaseHandle(handle);

        long before = server.RejectedRequests;
        AssertThat(server.IsHandleValid(handle)).IsFalse();

        long requestId = server.RequestDocumentLayout(handle, BuildDocument());
        AssertThat(requestId).IsEqual(TypographyServer.NotSubmitted);
        AssertThat(server.RejectedRequests).OverrideFailureMessage(
            "the rejection must be visible through RejectedRequests").IsEqual(before + 1);
    }

    [TestCase]
    public void DocumentResultsExposeElementsLinesAndDocument()
    {
        var server = TypographyServer.Instance;
        var handle = server.CreateHandle();

        try
        {
            long requestId = server.RequestDocumentLayout(handle, BuildDocument());
            var result = WaitForResult(server, handle, requestId);

            AssertThat(result.Error).IsNull();
            AssertThat(result.Elements is { Count: > 0 }).IsTrue();
            AssertThat(result.Lines is { Count: > 0 }).IsTrue();
            AssertThat(result.Document).IsNotNull();
            AssertThat(result.Document!.Pages.Count).IsGreater(0);
            AssertThat(result.ContentSize.Y).IsGreater(0f);
            AssertThat(result.Describe().Contains("lines=", StringComparison.Ordinal)).IsTrue();
        }
        finally
        {
            server.ReleaseHandle(handle);
        }
    }

    private static TypographyDocument BuildDocument()
    {
        var region = new RegionLayout
        {
            WritingMode = WritingMode.HorizontalTb,
            BlockExtent = 240f,
            Expansion = RegionExpansion.GrowInline,
        };
        var paragraph = new ParagraphLayout();
        paragraph.Elements.Add(TextElement("标点、断行与首行缩进的组合会被完整记录在结果里。"));
        paragraph.Elements.Add(TextElement("第二段用于验证多段落的结果计数。"));
        region.Paragraphs.Add(paragraph);

        var document = new TypographyDocument
        {
            Mode = TypographyDocumentMode.Flow,
            FlowDirection = FlowDirection.Vertical,
            Page = new PageStyle { Size = new Vector2(240f, 1f) },
        };
        document.Regions.Add(region);
        return document;
    }

    private static DrawElement TextElement(string text) => new()
    {
        Type = DrawElement.ElementType.Text,
        Text = text,
        Font = ThemeDB.FallbackFont,
        FontSize = 16,
        Color = new Color(0.1f, 0.1f, 0.1f),
    };

    private static LayoutResult WaitForResult(TypographyServer server, LayoutHandle handle, long requestId)
    {
        for (int attempt = 0; attempt < 600; attempt++)
        {
            while (server.TryGetResult(handle, out var result))
            {
                if (result.RequestId == requestId)
                    return result;
            }

            OS.DelayMsec(5);
        }

        throw new TimeoutException($"layout request {requestId} produced no result");
    }
}
