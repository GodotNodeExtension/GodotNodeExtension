using System;
using System.Collections.Generic;
using Godot;
using GodotNodeExtension.Component.Typography.Core.Model;

namespace GodotNodeExtension.Component.Typography.Core;

/// <summary>
/// Assigns a region's broken lines to pages and columns. It is the document path's page builder: unlike the
/// legacy greedy paginator it can move a break at a paragraph boundary to honour soft orphan/widow targets,
/// without touching the line breaking or the text.
/// </summary>
internal static class RegionPageBuilder
{
    /// <summary>Assign page indices to lines inside one region.</summary>
    /// <param name="lines">Lines in region-local coordinates, in reading order.</param>
    /// <param name="pageExtent">Available block extent of one page/column slot.</param>
    /// <param name="requirements">Resolved soft requirements for the region.</param>
    /// <returns>The number of pages used; 0 for an empty list.</returns>
    public static int AssignPages(
        IReadOnlyList<LayoutLine> lines,
        float pageExtent,
        TypographyRequirements requirements)
    {
        if (lines.Count == 0)
            return 0;

        if (pageExtent <= 0f)
        {
            foreach (LayoutLine line in lines)
                line.PageIndex = 0;

            return 1;
        }

        int page = 0;
        int index = 0;

        while (index < lines.Count)
        {
            // Start each page at the first line that actually belongs to it. Advancing by a fixed extent
            // accumulated line-spacing drift and could leave a line just past the page's body.
            float pageTop = lines[index].Y;
            float pageBottom = pageTop + pageExtent;
            int end = index;

            // A line taller than the page still gets a page of its own; splitting it is not the page builder's job.
            if (lines[index].Y + lines[index].Height <= pageBottom + 0.001f)
            {
                while (end + 1 < lines.Count
                       && lines[end + 1].Y + lines[end + 1].Height <= pageBottom + 0.001f)
                {
                    end++;
                }
            }

            end = AdjustForParagraphConstraints(lines, index, end, pageBottom, requirements);

            for (int i = index; i <= end; i++)
                lines[i].PageIndex = page;

            if (requirements.PageFill == PageFillPolicy.Flush && end > index)
                FillPage(lines, index, end, pageTop, pageExtent);

            index = end + 1;
            page++;
        }

        return page;
    }

    /// <summary>
    /// Assign vertical-writing lines to pages by block-axis extent. A vertical line is a whole column; a page
    /// contains as many columns as fit across the page, then the next page starts to its left.
    /// </summary>
    /// <param name="lines">Lines in reading order.</param>
    /// <param name="pageExtent">Content width of one page body, in pixels.</param>
    /// <returns>The number of pages used.</returns>
    public static int AssignVerticalPages(IReadOnlyList<LayoutLine> lines, float pageExtent)
    {
        if (lines.Count == 0)
            return 0;

        if (pageExtent <= 0f)
        {
            foreach (LayoutLine line in lines)
                line.PageIndex = 0;

            return 1;
        }

        int page = 0;
        int index = 0;

        while (index < lines.Count)
        {
            float pageRight = BlockRight(lines[index]);
            int end = index;

            while (end + 1 < lines.Count
                   && pageRight - BlockLeft(lines[end + 1]) <= pageExtent + 0.001f)
            {
                end++;
            }

            for (int i = index; i <= end; i++)
                lines[i].PageIndex = page;

            index = end + 1;
            page++;
        }

        return page;
    }

    private static void FillPage(
        IReadOnlyList<LayoutLine> lines,
        int start,
        int end,
        float pageTop,
        float pageExtent)
    {
        float bottom = lines[end].Y + lines[end].Height;
        float targetBottom = pageTop + pageExtent;
        float extra = targetBottom - bottom;

        if (extra <= 0.5f)
            return;

        float gap = extra / (end - start);
        for (int i = start + 1; i <= end; i++)
            ShiftLine(lines[i], gap * (i - start));
    }

    private static void ShiftLine(LayoutLine line, float delta)
    {
        line.Y += delta;
        for (int i = 0; i < line.Elements.Count; i++)
        {
            LayoutElement element = line.Elements[i];
            element.Position = new Vector2(element.Position.X, element.Position.Y + delta);
            element.BaselineY += delta;

            if (element.GlyphRun is { } glyphs)
                element = element with
                {
                    GlyphRun = glyphs with { Origin = new Vector2(glyphs.Origin.X, glyphs.Origin.Y + delta) },
                };

            line.Elements[i] = element;
        }
    }

    private static float BlockLeft(LayoutLine line)
    {
        float left = float.MaxValue;
        bool found = false;

        foreach (LayoutElement element in line.Elements)
        {
            left = MathF.Min(left, element.Position.X - element.Size.X);
            found = true;
        }

        return found ? left : 0f;
    }

    private static float BlockRight(LayoutLine line)
    {
        float right = float.MinValue;
        bool found = false;

        foreach (LayoutElement element in line.Elements)
        {
            right = MathF.Max(right, element.Position.X);
            found = true;
        }

        return found ? right : 0f;
    }

    private static int AdjustForParagraphConstraints(
        IReadOnlyList<LayoutLine> lines,
        int pageStart,
        int pageEnd,
        float pageBottom,
        TypographyRequirements requirements)
    {
        int orphans = requirements.Orphans ?? 0;
        int widows = requirements.Widows ?? 0;

        if (orphans <= 0 && widows <= 0)
            return pageEnd;

        // Only a break inside one paragraph can create a widow/orphan. A break between paragraphs is fine.
        if (pageEnd + 1 >= lines.Count
            || lines[pageEnd].ParagraphIndex != lines[pageEnd + 1].ParagraphIndex)
        {
            return pageEnd;
        }

        int paragraph = lines[pageEnd].ParagraphIndex;
        int paragraphStart = pageEnd;
        while (paragraphStart > 0 && lines[paragraphStart - 1].ParagraphIndex == paragraph)
            paragraphStart--;

        int paragraphEnd = pageEnd;
        while (paragraphEnd + 1 < lines.Count && lines[paragraphEnd + 1].ParagraphIndex == paragraph)
            paragraphEnd++;

        // Move the break earlier when the next page would get too few lines. This only makes the current page
        // shorter, so it cannot overflow.
        if (widows > 0)
        {
            while (pageEnd > pageStart
                   && paragraphEnd - pageEnd < widows
                   && pageEnd - paragraphStart + 1 > orphans)
            {
                pageEnd--;
            }
        }

        // Move the break later when the current page has too few lines, but only when the target page allows
        // overfull or the extra lines actually fit.
        if (orphans > 0 && pageEnd - paragraphStart + 1 < orphans)
        {
            bool allowOverfull = requirements.AllowPageOverfull == true;

            while (pageEnd + 1 <= paragraphEnd
                   && pageEnd - paragraphStart + 1 < orphans)
            {
                float nextBottom = lines[pageEnd + 1].Y + lines[pageEnd + 1].Height;
                if (!allowOverfull && nextBottom > pageBottom + 0.001f)
                    break;

                pageEnd++;
            }
        }

        // Keep-with-next: if the keeping paragraph ends at this page and the following paragraph starts on the
        // next page, move the whole keeping paragraph forward when the page already has earlier content.
        if (pageEnd + 1 < lines.Count
            && lines[pageEnd].KeepWithNext
            && lines[pageEnd + 1].ParagraphIndex != paragraph)
        {
            int keepingParagraphStart = pageEnd;
            while (keepingParagraphStart > 0
                   && lines[keepingParagraphStart - 1].ParagraphIndex == paragraph)
            {
                keepingParagraphStart--;
            }

            if (keepingParagraphStart > pageStart)
                pageEnd = keepingParagraphStart - 1;
        }

        return pageEnd;
    }
}
