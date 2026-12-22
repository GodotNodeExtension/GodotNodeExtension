using System.Collections.Generic;
using GodotNodeExtension.Component.Typography.Core.Model;
using GodotNodeExtension.Component.Typography.Languages;

namespace GodotNodeExtension.Component.Typography.Core;

/// <summary>
/// Assigns broken lines to pages when a request limits both axes. Line breaking is unchanged: pagination only
/// decides which page each whole line belongs to, so a line is never split between two pages.
/// </summary>
internal static class Paginator
{
    /// <summary>
    /// Whether a request asks for page layout. A page has a definite inline length and block extent; for vertical
    /// writing the caller has to ask explicitly, because both limits already describe ordinary flow there.
    /// </summary>
    /// <param name="settings">Request settings.</param>
    /// <param name="typography">Resolved typography for the request.</param>
    /// <returns>True when the result should be paginated.</returns>
    public static bool IsPaged(TypographySettings settings, ResolvedTypography typography)
    {
        if (settings.Paginate is { } requested)
            return requested;

        return typography.WritingMode == WritingMode.HorizontalTb
               && settings.MaxWidth > 0f
               && settings.MaxHeight > 0f;
    }

    /// <summary>
    /// Assign every line, and every element on it, a zero-based page index.
    /// <para>
    /// The block coordinate on a line stays in document coordinates. A consumer that draws one page uses
    /// <see cref="LayoutLine.PageIndex"/> to select the lines and subtracts the page's own block offset; this keeps
    /// one line pipeline for flow and paged requests and makes a page a view of the same layout, not a second one.
    /// </para>
    /// </summary>
    /// <param name="lines">Lines to paginate, in document order.</param>
    /// <param name="settings">Request settings.</param>
    /// <param name="typography">Resolved typography for the request.</param>
    /// <returns>The number of pages, or 0 when there are no lines.</returns>
    public static int AssignPages(
        List<LayoutLine> lines,
        TypographySettings settings,
        ResolvedTypography typography)
    {
        if (lines.Count == 0)
            return 0;

        if (!IsPaged(settings, typography))
        {
            foreach (LayoutLine line in lines)
            {
                line.PageIndex = 0;
                for (int i = 0; i < line.Elements.Count; i++)
                {
                    LayoutElement element = line.Elements[i];
                    element.PageIndex = 0;
                    line.Elements[i] = element;
                }
            }

            return 1;
        }

        // Pages advance along the block axis: down the page in horizontal writing, leftward across the columns
        // in vertical writing. The other limit is the page's inline length, not a second block extent.
        bool vertical = typography.WritingMode != WritingMode.HorizontalTb;
        float pageExtent = (vertical ? settings.MaxWidth : settings.MaxHeight) - (typography.Padding * 2f);

        if (pageExtent <= 0f)
        {
            // A page with no content area cannot be paginated meaningfully; keep one page and let the caller see
            // that the request is degenerate instead of silently dropping every line.
            foreach (LayoutLine line in lines)
            {
                line.PageIndex = 0;
                for (int i = 0; i < line.Elements.Count; i++)
                {
                    LayoutElement element = line.Elements[i];
                    element.PageIndex = 0;
                    line.Elements[i] = element;
                }
            }

            return 1;
        }

        float pageTop = typography.Padding;
        int page = 0;

        foreach (LayoutLine line in lines)
        {
            float bottom = line.Y + line.Height;

            // Move the whole line to the next page when it crosses the current page's content boundary. A line
            // taller than a page is placed on the page it starts on; splitting it is exactly what this stage must
            // not do.
            while (line.Height <= pageExtent
                   && bottom > pageTop + pageExtent + 0.001f)
            {
                page++;
                pageTop += pageExtent;
            }

            line.PageIndex = page;
            for (int i = 0; i < line.Elements.Count; i++)
            {
                LayoutElement element = line.Elements[i];
                element.PageIndex = page;
                line.Elements[i] = element;
            }
        }

        return page + 1;
    }
}

