using System;
using System.Collections.Generic;

namespace GodotNodeExtension.Component.Typography.Core.Model;

/// <summary>
/// A host-defined ordered section boundary. The engine knows only its order, optional identity/title and page
/// policies; it does not infer that a section is a cover, a table of contents or a body chapter.
/// </summary>
public sealed class DocumentSection
{
    /// <summary>Stable identifier used by page furniture and the host's document system.</summary>
    public string? Id { get; init; }

    /// <summary>Host-defined role/tag for this section, such as a publication-specific name. The engine never interprets it.</summary>
    public string? Role { get; init; }

    /// <summary>Host-defined metadata carried through layout for the pre-system's own use.</summary>
    public IReadOnlyDictionary<string, string> Metadata { get; init; } =
        new Dictionary<string, string>();

    /// <summary>Human-readable section title, used by section/subsection fields.</summary>
    public string? Title { get; init; }

    /// <summary>Page template override for this section, or null for the document page template.</summary>
    public PageStyle? Page { get; init; }

    /// <summary>Page numbering policy for this section, or null to continue the document policy.</summary>
    public PageNumberingStyle? Numbering { get; init; }

    /// <summary>Header/footer policy for this section, or null for the document policy.</summary>
    public PageFurniturePolicy? Furniture { get; init; }

    /// <summary>Regions that make up this section, in reading order.</summary>
    public List<RegionLayout> Regions { get; } = [];
}

/// <summary>How a section's page labels are produced.</summary>
public enum PageNumberMode
{
    /// <summary>Do not show a page number.</summary>
    None,

    /// <summary>Continue the previous section's sequence.</summary>
    Continue,

    /// <summary>Restart at <see cref="PageNumberingStyle.StartNumber"/>.</summary>
    Restart,

    /// <summary>Lower-case Roman numerals.</summary>
    LowerRoman,

    /// <summary>Upper-case Roman numerals.</summary>
    UpperRoman,
}

/// <summary>Page label/number policy for a document section.</summary>
public sealed class PageNumberingStyle
{
    /// <summary>How the number sequence continues.</summary>
    public PageNumberMode Mode { get; init; } = PageNumberMode.Continue;

    /// <summary>First number when <see cref="Mode"/> restarts or starts a Roman section.</summary>
    public int StartNumber { get; init; } = 1;

    /// <summary>Format string; <c>{n}</c> is the label and <c>{total}</c> the counted page total.</summary>
    public string Format { get; init; } = "{n}";

    /// <summary>Whether these pages count toward the document/page total.</summary>
    public bool CountInTotal { get; init; } = true;
}

/// <summary>
/// Header/footer policy at document or section level. Bands are templates: their layout is shared, while fields
/// such as the current page or chapter title resolve per page.
/// </summary>
public sealed class PageFurniturePolicy
{
    /// <summary>Default header template, or null.</summary>
    public PageBandStyle? Header { get; init; }

    /// <summary>Default footer template, or null.</summary>
    public PageBandStyle? Footer { get; init; }

    /// <summary>Per-page exceptions, applied in order.</summary>
    public List<PageFurnitureOverride> Overrides { get; } = [];

    /// <summary>Add a per-page exception.</summary>
    /// <param name="exception">Exception to add.</param>
    public void AddOverride(PageFurnitureOverride exception)
    {
        ArgumentNullException.ThrowIfNull(exception);
        Overrides.Add(exception);
    }
}

/// <summary>An exception to the section/document furniture policy for one page or page range.</summary>
public sealed class PageFurnitureOverride
{
    /// <summary>Zero-based page index this exception applies to, or null for a range.</summary>
    public int? PageIndex { get; init; }

    /// <summary>First zero-based page of a range, when <see cref="PageIndex"/> is null.</summary>
    public int FirstPage { get; init; }

    /// <summary>Last zero-based page of a range; -1 means to the end of the section.</summary>
    public int LastPage { get; init; } = -1;

    /// <summary>Whether to suppress the header on matching pages.</summary>
    public bool SuppressHeader { get; init; }

    /// <summary>Whether to suppress the footer on matching pages.</summary>
    public bool SuppressFooter { get; init; }

    /// <summary>Whether to suppress the page number on matching pages.</summary>
    public bool SuppressPageNumber { get; init; }
}

/// <summary>Dynamic value a page-band element resolves to at page generation time.</summary>
public enum PageFieldKind
{
    /// <summary>No dynamic field; the element text is literal.</summary>
    None,

    /// <summary>Current page label.</summary>
    CurrentPage,

    /// <summary>Total counted pages.</summary>
    PageCount,

    /// <summary>Current section title.</summary>
    SectionTitle,

    /// <summary>Current host-defined subsection title.</summary>
    SubsectionTitle,
}
