using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using GodotNodeExtension.Component.Typography.Core.Model;
using GodotNodeExtension.Component.Typography.Languages.Profiles;

namespace GodotNodeExtension.Component.Typography.Languages;

/// <summary>
/// Resolves a BCP-47 language tag to a <see cref="LanguageProfile"/>, and merges that profile with the
/// explicit overrides of a request.
/// <para>
/// Matching walks from the most specific tag to the least: <c>zh-Hant-HK</c> → <c>zh-Hant</c> →
/// <c>zh</c> → <see cref="Und"/>. An unregistered language never silently becomes Chinese; it lands on
/// <see cref="Und"/>, which is the explicit "no language assumption" path.
/// </para>
/// </summary>
public sealed class LanguageProfileRegistry
{
    private readonly ConcurrentDictionary<string, LanguageProfile> _profiles =
        new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Process-wide registry with the built-in profiles.</summary>
    public static LanguageProfileRegistry Shared { get; } = CreateDefault();

    /// <summary>The profile used when a document declares no language or an unknown one.</summary>
    public LanguageProfile Und { get; }

    private LanguageProfileRegistry(LanguageProfile und)
    {
        Und = und;
        Register(und);
    }

    /// <summary>
    /// Create the registry with the built-in profiles the engine ships with.
    /// </summary>
    /// <returns>A registry containing the built-in profiles.</returns>
    public static LanguageProfileRegistry CreateDefault()
    {
        var registry = new LanguageProfileRegistry(BuiltInProfiles.NoLanguageAssumption);

        registry.Register(BuiltInProfiles.English);
        registry.Register(BuiltInProfiles.EnglishBritish);
        registry.Register(BuiltInProfiles.German);
        registry.Register(BuiltInProfiles.French);
        registry.Register(BuiltInProfiles.ChineseSimplified);
        registry.Register(BuiltInProfiles.ChineseTraditional);
        registry.Register(BuiltInProfiles.GenericChinese);
        registry.Register(BuiltInProfiles.Japanese);
        registry.Register(BuiltInProfiles.Korean);
        registry.Register(BuiltInProfiles.Arabic);
        registry.Register(BuiltInProfiles.Hebrew);
        registry.Register(BuiltInProfiles.Hindi);
        registry.Register(BuiltInProfiles.Marathi);
        registry.Register(BuiltInProfiles.Nepali);
        registry.Register(BuiltInProfiles.Bengali);
        registry.Register(BuiltInProfiles.Punjabi);
        registry.Register(BuiltInProfiles.Gujarati);
        registry.Register(BuiltInProfiles.Tamil);
        registry.Register(BuiltInProfiles.Telugu);
        registry.Register(BuiltInProfiles.Kannada);
        registry.Register(BuiltInProfiles.Malayalam);
        registry.Register(BuiltInProfiles.Sinhala);

        return registry;
    }

    /// <summary>
    /// Register a profile, replacing any profile with the same id. Used by the built-ins, and by hosts
    /// that want to override a language without touching the framework.
    /// </summary>
    /// <param name="profile">The profile to register.</param>
    /// <exception cref="ArgumentNullException">When <paramref name="profile"/> is null.</exception>
    /// <exception cref="ArgumentException">
    /// When the profile names a feature the registry does not have, or a combination that conflicts. A profile
    /// is checked when it is registered rather than when it is used, so a broken language pack fails loudly
    /// instead of quietly laying text out with a fallback rule.
    /// </exception>
    public void Register(LanguageProfile profile)
    {
        ArgumentNullException.ThrowIfNull(profile);

        IReadOnlyList<string> problems =
            Core.TypographyFeatureRegistry.Shared.Validate([profile.Parameters.BoundaryRuleFeature]);

        // A class set the engine cannot find would silently mean "no prohibition rules", which is the opposite
        // of what a language pack that names one is asking for.
        if (KinsokuClassSets.Find(profile.Parameters.ProhibitionClassSetId) is null)
        {
            problems = [.. problems,
                $"prohibition class set '{profile.Parameters.ProhibitionClassSetId}' is not registered "
                + $"(known: {string.Join(", ", KinsokuClassSets.RegisteredIds)})"];
        }

        // Vertical writing has contracts but no implementation, so a profile that asks for it is a bug in the
        // language pack rather than something to lay out horizontally while pretending otherwise.
        if (profile.Parameters.WritingMode is not (WritingMode.HorizontalTb or WritingMode.VerticalRl))
        {
            problems = [.. problems,
                $"writing mode '{profile.Parameters.WritingMode}' is not implemented yet "
                + $"(only '{WritingMode.VerticalRl}' joins '{WritingMode.HorizontalTb}')"];
        }

        // A band reserved above the line and an annotation set down a column are two different pieces of
        // geometry: the band is as deep as the annotation is tall, while a column runs along the base character
        // and needs room beside it. A profile that asks for both describes a layout that cannot exist, so it is
        // refused where the other conflicts are.
        if (profile.Parameters.RubyPlacement == RubyPlacement.ReserveAbove
            && profile.Parameters.RubyOrientation == RubyOrientation.Vertical)
        {
            problems = [.. problems,
                $"ruby placement '{profile.Parameters.RubyPlacement}' cannot carry a "
                + $"'{profile.Parameters.RubyOrientation}' annotation: the band above the line is not where a "
                + "column of annotation symbols is set (use ReserveBeside)"];
        }

        if (problems.Count > 0)
        {
            throw new ArgumentException(
                $"profile '{profile.Id}' cannot be registered: {string.Join("; ", problems)}",
                nameof(profile));
        }

        _profiles[profile.Id] = profile;
    }

    /// <summary>
    /// Resolve a language tag to a profile.
    /// </summary>
    /// <param name="languageTag">
    /// BCP-47 tag, or null/empty for "not specified" (resolves to <see cref="Und"/>).
    /// </param>
    /// <returns>The most specific registered profile, never null.</returns>
    public LanguageProfile Resolve(string? languageTag)
    {
        if (string.IsNullOrWhiteSpace(languageTag))
            return Und;

        string tag = Normalize(languageTag);

        // Most specific first, then progressively drop subtags.
        for (string candidate = tag; candidate.Length > 0; candidate = Parent(candidate))
        {
            if (_profiles.TryGetValue(candidate, out var profile))
                return profile;
        }

        return Und;
    }

    /// <summary>
    /// Merge a request's settings with its language profile into the effective parameters the pipeline
    /// stages read. An explicit value on the request always wins; everything else comes from the profile.
    /// </summary>
    /// <param name="settings">Request-level settings (geometry plus optional overrides).</param>
    /// <returns>The effective typography parameters for this request.</returns>
    /// <exception cref="ArgumentNullException">When <paramref name="settings"/> is null.</exception>
    public ResolvedTypography Resolve(TypographySettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);

        return Resolve(settings, Resolve(settings.LanguageTag));
    }

    /// <summary>
    /// Merge a request's settings with the profile of one paragraph.
    /// <para>
    /// A paragraph that names its own language gets that language's defaults (its boundary rule set, its script
    /// spacing, the indent and spacing its convention prescribes) while the request's explicit overrides still
    /// win: the caller asked for those, and a paragraph's language does not silently undo them.
    /// </para>
    /// </summary>
    /// <param name="settings">Request-level settings (geometry plus optional overrides).</param>
    /// <param name="paragraph">The paragraph being resolved, or null for a paragraph without overrides.</param>
    /// <returns>The effective typography parameters for that paragraph.</returns>
    /// <exception cref="ArgumentNullException">When <paramref name="settings"/> is null.</exception>
    public ResolvedTypography Resolve(TypographySettings settings, ParagraphSettings? paragraph)
    {
        ArgumentNullException.ThrowIfNull(settings);

        if (paragraph is null)
            return Resolve(settings);

        if (paragraph.LanguageTag is null or "" && paragraph.Requirements is null)
            return Resolve(settings);

        return Resolve(
            settings,
            Resolve(paragraph.LanguageTag ?? settings.LanguageTag),
            paragraph.Requirements);
    }

    /// <summary>
    /// Merge a request's settings with a paragraph's language, named directly.
    /// <para>
    /// This is the form the compile phase uses: a segment knows the language tag of the paragraph it belongs
    /// to (<see cref="Core.Model.TextSegment.LanguageTag"/>) but not the settings object it came from, and
    /// shaping and display-form selection need the merge before any paragraph structure is resolved.
    /// </para>
    /// </summary>
    /// <param name="settings">Request-level settings (geometry plus optional overrides).</param>
    /// <param name="paragraphLanguageTag">Language of the paragraph, or null when it declares none.</param>
    /// <returns>The effective typography parameters for that paragraph.</returns>
    /// <exception cref="ArgumentNullException">When <paramref name="settings"/> is null.</exception>
    public ResolvedTypography Resolve(TypographySettings settings, string? paragraphLanguageTag)
    {
        ArgumentNullException.ThrowIfNull(settings);

        if (paragraphLanguageTag is null or "")
            return Resolve(settings);

        return Resolve(settings, Resolve(paragraphLanguageTag));
    }

    /// <summary>
    /// Merge a request's settings with a paragraph's language and paragraph-local requirements.
    /// </summary>
    /// <param name="settings">Request-level settings.</param>
    /// <param name="paragraphLanguageTag">Language of the paragraph, or null when it declares none.</param>
    /// <param name="paragraphRequirements">Paragraph-local requirements, or null.</param>
    /// <returns>The effective typography parameters for that paragraph.</returns>
    internal ResolvedTypography Resolve(
        TypographySettings settings,
        string? paragraphLanguageTag,
        TypographyRequirements? paragraphRequirements)
    {
        ArgumentNullException.ThrowIfNull(settings);

        if (paragraphLanguageTag is null or "" && paragraphRequirements is null)
            return Resolve(settings);

        return Resolve(
            settings,
            Resolve(paragraphLanguageTag ?? settings.LanguageTag),
            paragraphRequirements);
    }

    /// <summary>
    /// Merge a request's settings with one profile.
    /// </summary>
    /// <param name="settings">Request-level settings.</param>
    /// <param name="profile">Profile whose defaults fill in what the request leaves open.</param>
    /// <param name="paragraphRequirements">Paragraph-local requirements, or null.</param>
    /// <returns>The effective typography parameters.</returns>
    private static ResolvedTypography Resolve(
        TypographySettings settings,
        LanguageProfile profile,
        TypographyRequirements? paragraphRequirements = null)
    {
        var parameters = profile.Parameters;
        TypographyRequirements? requirements = paragraphRequirements is null
            ? settings.Requirements
            : paragraphRequirements.Merge(settings.Requirements);

        return new ResolvedTypography
        {
            Profile = profile,
            MaxWidth = settings.MaxWidth,
            MaxHeight = settings.MaxHeight,
            Padding = settings.Padding,
            WrapRegions = settings.WrapRegions,
            GridStep = settings.GridStep,
            GridOrigin = settings.GridOrigin,
            TabStops = settings.TabStops,
            DefaultTabStopEm = settings.DefaultTabStopEm,
            LineSpacing = settings.LineSpacing,
            LineHeight = settings.LineHeight,
            Baseline = requirements?.Baseline ?? settings.Baseline ?? parameters.Baseline,
            ParagraphSpacing = requirements?.ParagraphSpacing ?? settings.ParagraphSpacing,
            Alignment = requirements?.Alignment ?? settings.Alignment ?? parameters.Alignment,
            FirstLineIndent = requirements?.FirstLineIndent ?? settings.FirstLineIndent ?? parameters.FirstLineIndent,
            BoundaryRuleFeature = parameters.BoundaryRuleFeature,
            EnableLineProhibition = requirements?.EnableLineProhibition
                                    ?? settings.EnableLineProhibition
                                    ?? parameters.EnableLineProhibition,
            ProhibitionLevel = requirements?.ProhibitionLevel
                               ?? settings.ProhibitionLevel
                               ?? parameters.ProhibitionLevel,
            EnableCjkLatinSpacing = requirements?.EnableCjkLatinSpacing
                                    ?? settings.EnableCjkLatinSpacing
                                    ?? parameters.EnableCjkLatinSpacing,
            CjkLatinSpacingEm = requirements?.CjkLatinSpacingEm
                                ?? settings.CjkLatinSpacingEm
                                ?? parameters.CjkLatinSpacingEm,
            EnablePunctuationCompression = requirements?.EnablePunctuationCompression
                                           ?? settings.EnablePunctuationCompression
                                           ?? parameters.EnablePunctuationCompression,
            Direction = settings.Direction ?? parameters.Direction,
            OpenTypeLanguageTag = parameters.OpenTypeLanguageTag,
            EnableLetterformSubstitution = requirements?.EnableLetterformSubstitution
                                           ?? settings.EnableLetterformSubstitution
                                           ?? parameters.EnableLetterformSubstitution,
            Letterforms = parameters.Letterforms,
            ProhibitionClassSet = KinsokuClassSets.Find(parameters.ProhibitionClassSetId)
                                  ?? KinsokuClassSets.Legacy,
            CjkLatinSpacingMinEm = requirements?.CjkLatinSpacingMinEm ?? parameters.CjkLatinSpacingMinEm,
            CjkLatinSpacingMaxEm = requirements?.CjkLatinSpacingMaxEm ?? parameters.CjkLatinSpacingMaxEm,
            LineEndPunctuation = requirements?.LineEndPunctuation ?? parameters.LineEndPunctuation,
            WritingMode = ResolveWritingMode(settings.WritingMode, parameters.WritingMode),
            HangingPunctuation = requirements?.HangingPunctuation ?? parameters.HangingPunctuation,
            Hyphenation = Core.Hyphenation.HyphenationPatternSets.Find(parameters.HyphenationPatternsId),
            EnableHyphenation = requirements?.EnableHyphenation ?? settings.EnableHyphenation ?? true,
            HalfWidthOpeningBracketAtLineHead = requirements?.HalfWidthOpeningBracketAtLineHead
                                                 ?? parameters.HalfWidthOpeningBracketAtLineHead,
            RubyPlacement = requirements?.RubyPlacement ?? parameters.RubyPlacement,
            RubyOrientation = requirements?.RubyOrientation ?? parameters.RubyOrientation,
            AnnotationGridEm = parameters.AnnotationGridEm,
            SpreadRubyBaseAtLineStart = requirements?.SpreadRubyBaseAtLineStart
                                        ?? parameters.SpreadRubyBaseAtLineStart,
            MinimumAnnotationGapEm = requirements?.MinimumAnnotationGapEm ?? parameters.MinimumAnnotationGapEm,
            CentredPunctuation = requirements?.CentredPunctuation ?? parameters.CentredPunctuation,
            EmphasisSide = requirements?.EmphasisSide ?? parameters.EmphasisSide,
            EmphasisMarkSizeEm = requirements?.EmphasisMarkSizeEm ?? parameters.EmphasisMarkSizeEm,
            Requirements = TypographyRequirementsResolver.Resolve(parameters, requirements, null),
        };
    }

    /// <summary>
    /// The writing mode in effect for a request: its override, or what the language's profile says.
    /// <para>
    /// A vertical mode fails here instead of being laid out horizontally. The vocabulary for vertical layout (the
    /// inline/block axis abstraction) is in place but the stages still express geometry in Godot axes, so a
    /// vertical request would come back as a horizontal document that claims to be vertical - the same quiet
    /// wrongness this registry already refuses when a profile is registered.
    /// </para>
    /// </summary>
    /// <param name="requested">The request's override, or null to use the profile's mode.</param>
    /// <param name="fromProfile">The mode the language's profile declares.</param>
    /// <returns>The mode to lay out in.</returns>
    /// <exception cref="NotSupportedException">When a vertical mode is requested and cannot be honoured yet.</exception>
    private static WritingMode ResolveWritingMode(WritingMode? requested, WritingMode fromProfile)
    {
        WritingMode mode = requested ?? fromProfile;

        if (mode != WritingMode.HorizontalTb && mode != WritingMode.VerticalRl)
        {
            throw new NotSupportedException(
                $"writing mode '{mode}' is not implemented yet: only '{WritingMode.VerticalRl}' can be laid out "
                + "vertically today");
        }

        return mode;

    }

    /// <summary>
    /// Normalize a tag for lookup: lowercase, underscores to hyphens, no surrounding whitespace.
    /// </summary>
    /// <param name="languageTag">The tag to normalize.</param>
    /// <returns>A lookup-friendly tag.</returns>
    private static string Normalize(string languageTag) =>
        languageTag.Trim().Replace('_', '-').ToLowerInvariant();

    /// <summary>
    /// The next less specific form of a tag, or an empty string when there is none.
    /// </summary>
    /// <param name="tag">A normalized tag.</param>
    /// <returns>The parent tag, e.g. <c>zh-hant-hk</c> → <c>zh-hant</c>.</returns>
    private static string Parent(string tag)
    {
        int separator = tag.LastIndexOf('-');
        return separator <= 0 ? string.Empty : tag[..separator];
    }
}
