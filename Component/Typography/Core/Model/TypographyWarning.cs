namespace GodotNodeExtension.Component.Typography.Core.Model;

/// <summary>Severity of a typography lint warning.</summary>
public enum TypographyWarningSeverity
{
    /// <summary>Informational: the layout is valid but a convention was not met.</summary>
    Info,

    /// <summary>A soft requirement was not met; the caller may want to adjust it.</summary>
    Warning,

    /// <summary>A hard layout expectation was violated.</summary>
    Error,
}

/// <summary>Suggested handling for a typography warning.</summary>
public enum TypographyWarningAction
{
    /// <summary>No action is suggested.</summary>
    None,

    /// <summary>Rebreak lines or redistribute a paragraph.</summary>
    AdjustLineBreaks,

    /// <summary>Change the page or region policy.</summary>
    ChangePagePolicy,

    /// <summary>The caller may need to edit the document content.</summary>
    EditContent,
}

/// <summary>
/// A structured lint result. Warnings never change layout geometry and never edit content; they tell the host
/// which soft requirement could not be met and what kind of decision may resolve it.
/// </summary>
public sealed class TypographyWarning
{
    /// <summary>Stable machine-readable code, for example <c>Typography.WidowUnresolved</c>.</summary>
    public string Code { get; init; } = string.Empty;

    /// <summary>Severity of this warning.</summary>
    public TypographyWarningSeverity Severity { get; init; } = TypographyWarningSeverity.Warning;

    /// <summary>Human-readable explanation.</summary>
    public string Message { get; init; } = string.Empty;

    /// <summary>Suggested handling.</summary>
    public TypographyWarningAction Action { get; init; }

    /// <summary>Zero-based page index the warning refers to, when known.</summary>
    public int? PageIndex { get; init; }

    /// <summary>Line index the warning refers to, when known.</summary>
    public int? LineIndex { get; init; }

    /// <summary>Paragraph index the warning refers to, when known.</summary>
    public int? ParagraphIndex { get; init; }
}
