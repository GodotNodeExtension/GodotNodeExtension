using System.Collections.Generic;
using GodotNodeExtension.Component.Typography.Core.Model;

namespace GodotNodeExtension.Component.Typography.Core;

/// <summary>
/// Checks soft page requirements after pagination. It never changes geometry or content; it only reports
/// requirements that the chosen page assignment could not satisfy.
/// </summary>
internal static class TypographyLinter
{
    /// <summary>Lint a paginated line list against the resolved requirements.</summary>
    /// <param name="lines">Lines in document order, with page indices assigned.</param>
    /// <param name="requirements">Resolved soft requirements.</param>
    /// <returns>Structured warnings, empty when every check passes.</returns>
    public static List<TypographyWarning> Lint(
        IReadOnlyList<LayoutLine> lines,
        TypographyRequirements requirements)
    {
        var warnings = new List<TypographyWarning>();
        int index = 0;

        while (index < lines.Count)
        {
            int paragraph = lines[index].ParagraphIndex;
            int end = index + 1;

            while (end < lines.Count && lines[end].ParagraphIndex == paragraph)
                end++;

            AddWidowOrphanWarnings(lines, index, end, requirements, warnings);
            index = end;
        }

        return warnings;
    }

    private static void AddWidowOrphanWarnings(
        IReadOnlyList<LayoutLine> lines,
        int start,
        int end,
        TypographyRequirements requirements,
        List<TypographyWarning> warnings)
    {
        int orphans = requirements.Orphans ?? 0;
        int widows = requirements.Widows ?? 0;

        if (orphans <= 0 && widows <= 0)
            return;

        for (int i = start + 1; i < end; i++)
        {
            if (lines[i - 1].PageIndex == lines[i].PageIndex)
                continue;

            int before = 0;
            int after = 0;

            for (int j = start; j < i; j++)
            {
                if (lines[j].PageIndex == lines[i - 1].PageIndex)
                    before++;
            }

            for (int j = i; j < end; j++)
            {
                if (lines[j].PageIndex == lines[i].PageIndex)
                    after++;
            }

            if ((orphans > 0 && before < orphans) || (widows > 0 && after < widows))
            {
                warnings.Add(new TypographyWarning
                {
                    Code = "Typography.WidowOrphanUnresolved",
                    Severity = TypographyWarningSeverity.Warning,
                    Message =
                        $"Paragraph {lines[i].ParagraphIndex} breaks with {before} line(s) before and {after} " +
                        $"after; the resolved requirement is orphans={orphans}, widows={widows}.",
                    Action = TypographyWarningAction.EditContent,
                    PageIndex = lines[i].PageIndex,
                    LineIndex = i,
                    ParagraphIndex = lines[i].ParagraphIndex,
                });
            }
        }
    }
}
