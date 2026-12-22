namespace GodotNodeExtension.Tests.Typography;

using GdUnit4;
using GodotNodeExtension.Component.Typography.Core.Model;
using GodotNodeExtension.Component.Typography.Languages;
using static GdUnit4.Assertions;

/// <summary>
/// The new requirements object is a language-defaulted, explicitly overridable set of soft rules. These cases
/// pin the first merge layer: request values win over the profile, and unset values keep the language default.
/// </summary>
[TestSuite]
[RequireGodotRuntime]
public class TypographyRequirementsTest
{
    [TestCase]
    public void RequestRequirementsOverrideTheLanguageDefaults()
    {
        var settings = new TypographySettings
        {
            LanguageTag = "zh-Hans",
            Requirements = new TypographyRequirements
            {
                FirstLineIndent = 0,
                Orphans = 3,
                PageFill = PageFillPolicy.Flush,
            },
        };

        ResolvedTypography resolved = LanguageProfileRegistry.Shared.Resolve(settings);

        AssertThat(resolved.FirstLineIndent).IsEqual(0);
        AssertThat(resolved.Requirements.FirstLineIndent).IsEqual(0);
        AssertThat(resolved.Requirements.Orphans).IsEqual(3);
        AssertThat(resolved.Requirements.PageFill).IsEqual(PageFillPolicy.Flush);
    }

    [TestCase]
    public void ParagraphRequirementsWinOverTheDocument()
    {
        var settings = new TypographySettings
        {
            LanguageTag = "zh-Hans",
            Requirements = new TypographyRequirements { FirstLineIndent = 2, Orphans = 3 },
        };

        ResolvedTypography resolved = LanguageProfileRegistry.Shared.Resolve(settings, new ParagraphSettings
        {
            FirstLineIndent = 0,
            Requirements = new TypographyRequirements { FirstLineIndent = 0, Orphans = 5 },
        });

        AssertThat(resolved.FirstLineIndent).IsEqual(0);
        AssertThat(resolved.Requirements.FirstLineIndent).IsEqual(0);
        AssertThat(resolved.Requirements.Orphans).IsEqual(5);
    }

    [TestCase]
    public void UnsetRequirementsKeepTheLanguageDefault()
    {
        ResolvedTypography resolved = LanguageProfileRegistry.Shared.Resolve(new TypographySettings
        {
            LanguageTag = "zh-Hans",
        });

        AssertThat(resolved.Requirements.Orphans).IsEqual(2);
        AssertThat(resolved.Requirements.Widows).IsEqual(2);
        AssertThat(resolved.Requirements.PageFill).IsEqual(PageFillPolicy.Ragged);
        AssertThat(resolved.Requirements.EnableLineProhibition).IsTrue();
    }
}
