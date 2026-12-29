using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using GodotNodeExtension.Component.PaperDoll.Model;
using GodotNodeExtension.Component.PaperDoll.Schema;

namespace GodotNodeExtension.Component.PaperDoll.Assets;

/// <summary>The result of loading a doll asset: the built model plus everything wrong with it.</summary>
/// <param name="Body">The base body, or null when the files carried no body section.</param>
/// <param name="Wardrobe">The wearables contributed by the files.</param>
/// <param name="Issues">Every finding, errors and warnings alike.</param>
public readonly record struct DollLoadResult(
    BaseBody? Body,
    Wardrobe? Wardrobe,
    IReadOnlyList<AssetIssue> Issues)
{
    /// <summary>
    /// The colour slots the files declared, or null when none did.
    /// </summary>
    /// <remarks>
    /// An init-only property rather than a positional parameter so that adding it did not have to touch
    /// every construction site, and so a caller that only wants the body can ignore it.
    /// </remarks>
    public IReadOnlyDictionary<string, int>? Palette { get; init; }

    /// <summary>True when no issue of severity <see cref="AssetIssueSeverity.Error"/> was reported.</summary>
    public bool Succeeded
    {
        get
        {
            foreach (var issue in Issues)
            {
                if (issue.Severity == AssetIssueSeverity.Error)
                {
                    return false;
                }
            }

            return true;
        }
    }

    /// <summary>Collects the issues into a multi-line report suitable for a log or an editor panel.</summary>
    /// <returns>One line per issue, or an empty string when there are none.</returns>
    public string DescribeIssues()
    {
        if (Issues.Count == 0)
        {
            return string.Empty;
        }

        var lines = new List<string>(Issues.Count);
        foreach (var issue in Issues)
        {
            lines.Add(issue.ToString());
        }

        return string.Join(Environment.NewLine, lines);
    }
}

/// <summary>
/// Reads the on-disk doll format into the runtime model, expanding mirrored variants and validating
/// every cross-reference on the way.
/// </summary>
/// <remarks>
/// <para>
/// <b>Loading never throws for bad content.</b> A malformed asset returns a result whose issues
/// describe what is wrong and, where recovery is possible, a partially usable model. An asset author
/// iterating in an editor needs the complete list of problems in one pass; throwing on the first
/// would turn every fix into a fresh round trip.
/// </para>
/// <para>
/// <b>Validation is the feature.</b> A doll asset is held together entirely by names, so a typo in a
/// bone reference is a silent no-op at runtime rather than a crash. Checking every reference against
/// the skeleton is what turns "the sleeve does not move" into an error that names the sleeve and the
/// missing bone. The hand-written format is only usable because this runs on every load.
/// </para>
/// </remarks>
public static class PaperDollAssets
{
    /// <summary>The format version this build writes and understands.</summary>
    public const int SupportedFormatVersion = 1;

    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        NumberHandling = JsonNumberHandling.AllowReadingFromString,
    };

    /// <summary>Parses a single doll file from JSON text.</summary>
    /// <param name="json">The file contents.</param>
    /// <returns>The parsed file and any findings; a parse failure yields one error issue.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="json"/> is null.</exception>
    public static (DollFileDto? File, IReadOnlyList<AssetIssue> Issues) Parse(string json)
    {
        ArgumentNullException.ThrowIfNull(json);
        try
        {
            var dto = JsonSerializer.Deserialize<DollFileDto>(json, Options);
            if (dto is null)
            {
                return (null, [new AssetIssue(AssetIssueSeverity.Error, "empty-json",
                    "The file deserialized to null; it is empty or contains only a null literal.")]);
            }

            if (dto.FormatVersion > SupportedFormatVersion)
            {
                // Refusing forward is deliberate: reading a newer file with older rules would drop
                // fields silently, which is worse than a clear refusal.
                return (dto, [new AssetIssue(AssetIssueSeverity.Error, "format-too-new",
                    string.Create(CultureInfo.InvariantCulture,
                        $"The file declares formatVersion {dto.FormatVersion} but this build understands up to " +
                        $"{SupportedFormatVersion}."))]);
            }

            var issues = new List<AssetIssue>();
            NormalizeNulls(dto, issues);
            return (dto, issues);
        }
        catch (JsonException ex)
        {
            return (null, [new AssetIssue(AssetIssueSeverity.Error, "json-parse",
                $"The file is not valid JSON: {ex.Message}")]);
        }
    }

    /// <summary>Loads a doll asset from JSON text.</summary>
    /// <param name="json">The file contents.</param>
    /// <returns>The built model and every finding.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="json"/> is null.</exception>
    public static DollLoadResult Load(string json)
    {
        var (file, issues) = Parse(json);
        var allIssues = new List<AssetIssue>(issues);
        if (file is null)
        {
            return new DollLoadResult(null, new Wardrobe(), allIssues);
        }

        return Build([file], allIssues);
    }
    /// <summary>Loads a doll asset from several files, merging their bodies and wardrobes.</summary>
    /// <param name="jsons">The file contents, in the order they should be merged.</param>
    /// <returns>The built model and every finding.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="jsons"/> is null.</exception>
    public static DollLoadResult LoadMany(IEnumerable<string> jsons)
    {
        ArgumentNullException.ThrowIfNull(jsons);
        var files = new List<DollFileDto>();
        var issues = new List<AssetIssue>();

        foreach (var json in jsons)
        {
            var (file, fileIssues) = Parse(json);
            issues.AddRange(fileIssues);
            if (file is not null)
            {
                files.Add(file);
            }
        }

        return files.Count == 0
            ? new DollLoadResult(null, new Wardrobe(), issues)
            : Build(files, issues);
    }

    /// <summary>Validates an already-built asset pair.</summary>
    /// <param name="body">The base body.</param>
    /// <param name="wardrobe">The wearables.</param>
    /// <returns>Every finding from the skeleton, meshes, parameters and outfit rules.</returns>
    /// <exception cref="ArgumentNullException">Thrown when an argument is null.</exception>
    public static IReadOnlyList<AssetIssue> Validate(BaseBody body, Wardrobe wardrobe)
    {
        ArgumentNullException.ThrowIfNull(body);
        ArgumentNullException.ThrowIfNull(wardrobe);

        var issues = new List<AssetIssue>();
        issues.AddRange(body.Skeleton.Validate());
        issues.AddRange(body.BodyParams.Validate(body.Skeleton, body.Name));
        issues.AddRange(OutfitResolver.Validate(body, wardrobe));
        ValidateVariants(body, wardrobe, issues);
        return issues;
    }

    private static DollLoadResult Build(List<DollFileDto> files, List<AssetIssue> issues)
    {
        BaseBody? body = null;
        var wardrobe = new Wardrobe();

        // Pass 1: establish the body. A file that only adds garments cannot have its slots or bones
        // resolved until this is done, and a garment-only collection is the normal way a large
        // wardrobe is organised, so the two concerns have to be separated.
        foreach (var file in files)
        {
            if (file.Body is null)
            {
                continue;
            }

            if (body is not null)
            {
                issues.Add(new AssetIssue(AssetIssueSeverity.Error, "duplicate-body",
                    $"'{file.Name}' declares a body, but a body was already loaded from another file. " +
                    "Merge the two body sections or load them separately."));
                continue;
            }

            body = BuildBody(file, issues);
        }

        // Pass 2: build every file's items against whichever body was found, or without one when the
        // caller only wants to inspect a wardrobe.
        foreach (var file in files)
        {
            CollectItems(file, wardrobe, issues, body);
        }

        if (body is not null)
        {
            issues.AddRange(Validate(body, wardrobe));
        }

        return new DollLoadResult(body, wardrobe, issues) { Palette = CollectPalette(files, issues) };
    }

    /// <summary>
    /// Merges every file's declared colour slots, later files winning.
    /// </summary>
    /// <remarks>
    /// A later file winning matches how the body and the items merge, and it is what lets a project
    /// restate one slot - "this wardrobe wants a darker line colour" - without copying the whole palette.
    /// </remarks>
    private static Dictionary<string, int>? CollectPalette(List<DollFileDto> files, List<AssetIssue> issues)
    {
        Dictionary<string, int>? palette = null;
        foreach (var file in files)
        {
            foreach (var slot in file.Palette)
            {
                if (string.IsNullOrWhiteSpace(slot.Name))
                {
                    issues.Add(new AssetIssue(AssetIssueSeverity.Error, "palette-without-name",
                        $"{file.Name}: a palette entry has no name, so nothing can reference its colour."));
                    continue;
                }

                if (!CharacterPalette.TryParsePackedRgb(slot.Color, out var packed))
                {
                    issues.Add(new AssetIssue(AssetIssueSeverity.Error, "bad-palette-color",
                        $"{file.Name}: palette slot '{slot.Name}' declares colour '{slot.Color}', which is not " +
                        "a #rrggbb value or a packed integer."));
                    continue;
                }

                palette ??= new Dictionary<string, int>(StringComparer.Ordinal);
                palette[slot.Name] = packed;
            }
        }

        return palette;
    }

    private static BaseBody? BuildBody(DollFileDto file, List<AssetIssue> issues)
    {
        var dto = file.Body!;
        var skeleton = new Skeleton();
        var context = file.Name;

        var boneNames = new HashSet<string>(StringComparer.Ordinal);
        foreach (var boneDto in dto.Bones)
        {
            if (string.IsNullOrWhiteSpace(boneDto.Name))
            {
                issues.Add(new AssetIssue(AssetIssueSeverity.Error, "bone-without-name",
                    $"{context}: a bone entry has no name; every bone reference is by name, so it cannot be used."));
                continue;
            }

            if (!boneNames.Add(boneDto.Name))
            {
                issues.Add(new AssetIssue(AssetIssueSeverity.Error, "duplicate-bone",
                    $"{context}: bone '{boneDto.Name}' is declared more than once; the later declaration was skipped."));
                continue;
            }

            if (boneDto.Head.Count < 2 || boneDto.Tail.Count < 2)
            {
                issues.Add(new AssetIssue(AssetIssueSeverity.Error, "bone-point-arity",
                    $"{context}: bone '{boneDto.Name}' needs head and tail of two numbers each."));
                continue;
            }

            skeleton.AddBone(new Bone
            {
                Name = boneDto.Name,
                ParentName = string.IsNullOrEmpty(boneDto.Parent) ? null : boneDto.Parent,
                Head = new Vec2(boneDto.Head[0], boneDto.Head[1]),
                Tail = new Vec2(boneDto.Tail[0], boneDto.Tail[1]),
                IsDeformer = boneDto.Deformer,
            });
        }

        foreach (var jointDto in dto.Joints)
        {
            if (!Enum.TryParse<JointDof>(jointDto.Dof, ignoreCase: true, out var dof))
            {
                issues.Add(new AssetIssue(AssetIssueSeverity.Error, "unknown-joint-dof",
                    $"{context}: joint '{jointDto.Name}' declares dof '{jointDto.Dof}'; expected fixed, hinge or all."));
                continue;
            }

            if (jointDto.At.Count < 2)
            {
                issues.Add(new AssetIssue(AssetIssueSeverity.Error, "joint-point-arity",
                    $"{context}: joint '{jointDto.Name}' needs an 'at' of two numbers."));
                continue;
            }

            skeleton.AddJoint(new Joint
            {
                Name = jointDto.Name,
                BoneName = jointDto.Bone,
                Position = new Vec2(jointDto.At[0], jointDto.At[1]),
                Dof = dof,
                MinDegrees = jointDto.Min,
                MaxDegrees = jointDto.Max,
            });
        }

        // Bind before anything resolves weights: the automatic binder walks bone segments and needs
        // resolved rest transforms.
        var bindIssues = skeleton.Validate();
        issues.AddRange(bindIssues);
        if (HasError(bindIssues))
        {
            // Without a coherent skeleton nothing downstream can be built meaningfully.
            return null;
        }

        skeleton.Bind();

        var body = new BaseBody
        {
            Name = file.Name,
            DesignWidth = dto.DesignWidth,
            DesignHeight = dto.DesignHeight,
            Skeleton = skeleton,
            BodyParams = new BodyParamSet(),
        };

        BuildBodyParams(dto, file.Name, body, issues);
        BuildBodySlots(dto, file.Name, body, issues);
        BuildGarmentSlots(dto, file.Name, body, issues);
        return body;
    }

    private static void BuildBodyParams(BodyDto dto, string context, BaseBody body, List<AssetIssue> issues)
    {
        foreach (var param in dto.BodyParams)
        {
            body.BodyParams.Declare(new BodyParamDef
            {
                Name = param.Name,
                Min = param.Min,
                Max = param.Max,
                Default = param.Default,
            });
        }

        foreach (var rule in dto.BodyParamRules)
        {
            if (!Enum.TryParse<BodyParamKind>(rule.Kind, ignoreCase: true, out var kind))
            {
                issues.Add(new AssetIssue(AssetIssueSeverity.Error, "unknown-body-param-kind",
                    $"{context}: body parameter rule for '{rule.Param}' declares kind '{rule.Kind}'; " +
                    "expected scaleX, scaleY, scale, translateX or translateY."));
                continue;
            }

            body.BodyParams.AddRule(new BodyParamRule
            {
                ParamName = rule.Param,
                BoneName = rule.Bone,
                Kind = kind,
                AtMin = rule.AtMin,
                AtMax = rule.AtMax,
            });
        }
    }

    private static void BuildBodySlots(BodyDto dto, string context, BaseBody body, List<AssetIssue> issues)
    {
        foreach (var slotDto in dto.BodySlots)
        {
            var mode = ResolveSlotMode(slotDto.Mode, slotDto.Variants, context, slotDto.Name, issues);

            var slot = new BodySlot
            {
                Name = slotDto.Name,
                Kind = SlotKind.Body,
                Mode = mode,
                DrawOrder = slotDto.DrawOrder,
                Anchor = BuildOptionalAnchor(slotDto.Layer),
                Tags = slotDto.Tags,
            };

            body.AddSlot(slot);

            // Expand and build every variant once, before registering any of them: a mirrored twin is
            // appended to the DTO list, so iterating the DTO while the expander mutates it would walk
            // the twins as well as the authored half.
            var built = ExpandVariants(slotDto.Variants, body, issues, $"{context}: slot '{slotDto.Name}'");
            foreach (var variant in built)
            {
                if (body.FindRenderable(variant.RenderableId) is not null)
                {
                    issues.Add(new AssetIssue(AssetIssueSeverity.Error, "duplicate-variant-id",
                        $"{context}: variant id '{variant.RenderableId}' is already used; identifiers must be " +
                        "unique across the whole asset because save data refers to them."));
                    continue;
                }

                body.AddRenderable(new Renderable
                {
                    Id = variant.RenderableId,
                    SlotName = slotDto.Name,
                    Mesh = variant.Mesh,
                    ColorSlotNames = variant.ColorSlotNames,
                    Tags = slotDto.Tags,
                    StrokeEnabled = variant.StrokeEnabled,
                    Opacity = variant.Opacity,
                });
            }
        }
    }

    /// <summary>
    /// Decides whether a slot draws one renderable or all of them.
    /// </summary>
    /// <remarks>
    /// A slot containing a mirrored variant is forced to <see cref="SlotMode.Multi"/>. The expander
    /// generates the twin as a second variant of the same region, so an exclusive slot would draw
    /// only one half of the doll — the shape of the bug is a missing arm, not an error message, and it
    /// is exactly the kind of failure that survives review.
    /// </remarks>
    private static SlotMode ResolveSlotMode(
        string? declared,
        List<VariantDto> variants,
        string context,
        string slotName,
        List<AssetIssue> issues)
    {
        var mirrored = false;
        foreach (var variant in variants)
        {
            mirrored |= variant.Mirror;
        }

        if (string.IsNullOrWhiteSpace(declared))
        {
            return mirrored ? SlotMode.Multi : SlotMode.Exclusive;
        }

        if (!Enum.TryParse<SlotMode>(declared, ignoreCase: true, out var mode))
        {
            issues.Add(new AssetIssue(AssetIssueSeverity.Error, "unknown-slot-mode",
                $"{context}: slot '{slotName}' declares mode '{declared}'; expected exclusive or multi."));
            return mirrored ? SlotMode.Multi : SlotMode.Exclusive;
        }

        if (mirrored && mode == SlotMode.Exclusive)
        {
            issues.Add(new AssetIssue(AssetIssueSeverity.Warning, "mirror-forces-multi",
                $"{context}: slot '{slotName}' declares mode exclusive but a variant is mirrored, so it was " +
                "treated as multi. An exclusive slot would drop one half."));
            return SlotMode.Multi;
        }

        return mode;
    }

    private static void BuildGarmentSlots(BodyDto dto, string context, BaseBody body, List<AssetIssue> issues)
    {
        foreach (var slotDto in dto.GarmentSlots)
        {
            if (slotDto.Layer is null)
            {
                issues.Add(new AssetIssue(AssetIssueSeverity.Error, "garment-slot-without-layer",
                    $"{context}: garment slot '{slotDto.Name}' has no layer; a garment slot needs an anchor " +
                    "so its position in the draw order survives slot changes."));
                continue;
            }

            body.AddSlot(new GarmentSlot
            {
                Name = slotDto.Name,
                Kind = SlotKind.Garment,
                Mode = ResolveGarmentSlotMode(slotDto.Mode, context, slotDto.Name, issues),
                Anchor = BuildOptionalAnchor(slotDto.Layer),
                ExclusiveGroup = slotDto.ExclusiveGroup,
                HideSlots = slotDto.Hide,
                CoverSlots = slotDto.Cover,
            });
        }
    }

    private static SlotMode ResolveGarmentSlotMode(
        string? declared, string context, string slotName, List<AssetIssue> issues)
    {
        if (string.IsNullOrWhiteSpace(declared))
        {
            return SlotMode.Exclusive;
        }

        if (Enum.TryParse<SlotMode>(declared, ignoreCase: true, out var mode))
        {
            return mode;
        }

        issues.Add(new AssetIssue(AssetIssueSeverity.Error, "unknown-slot-mode",
            $"{context}: garment slot '{slotName}' declares mode '{declared}'; expected exclusive or multi."));
        return SlotMode.Exclusive;
    }

    private static void CollectItems(DollFileDto file, Wardrobe wardrobe, List<AssetIssue> issues, BaseBody? body)
    {
        foreach (var itemDto in file.Items)
        {
            if (itemDto.Variants.Count == 0)
            {
                issues.Add(new AssetIssue(AssetIssueSeverity.Error, "item-without-variant",
                    $"{file.Name}: item '{itemDto.Id}' declares no variant, so nothing can be drawn for it."));
                continue;
            }

            var variants = ExpandVariants(
                itemDto.Variants, body, issues, $"{file.Name}: item '{itemDto.Id}'");

            // An item resolves to exactly one drawable. Its remaining variants are alternative styles,
            // which v1 has no picker for, so the extras are dropped and reported rather than
            // registered under identifiers the author never wrote - save data has to name what the
            // author named. The count is checked after mirror expansion, because a mirrored item
            // produces a twin that would otherwise disappear without a trace.
            if (variants.Count > 1)
            {
                issues.Add(new AssetIssue(AssetIssueSeverity.Warning, "item-extra-variants",
                    $"{file.Name}: item '{itemDto.Id}' declares {variants.Count} variants, but an item draws " +
                    "exactly one shape, so only the first ('" + variants[0].RenderableId + "') is used. " +
                    "Declare the others as separate items if they should be wearable too."));
            }

            var first = variants[0];
            var item = new Renderable
            {
                Id = itemDto.Id,
                SlotName = itemDto.Slot,
                Mesh = first.Mesh,
                ColorSlotNames = first.ColorSlotNames,
                Tags = itemDto.Tags,
                StrokeEnabled = first.StrokeEnabled,
                Opacity = first.Opacity,
            };

            wardrobe.Add(item);

            // Validate the item here when there is no body to validate against later. An item in a
            // garment-only file still has to name a bone, and the only body available to check it
            // against is the one loaded from another file.
            if (body is not null)
            {
                if (body.FindSlot(item.SlotName) is not { Kind: SlotKind.Garment })
                {
                    issues.Add(new AssetIssue(AssetIssueSeverity.Error, "unknown-item-slot",
                        $"{file.Name}: item '{item.Id}' targets slot '{item.SlotName}', which is not a declared " +
                        "garment slot."));
                }

                issues.AddRange(item.Mesh.Validate(body.Skeleton, $"item '{item.Id}'"));
            }
        }
    }

    /// <summary>A built variant, kept together with the identifier it was authored under.</summary>
    private readonly record struct BuiltVariant(
        string RenderableId,
        SkinnedMesh Mesh,
        IReadOnlyList<string> ColorSlotNames,
        bool StrokeEnabled,
        double Opacity);

    private static List<BuiltVariant> ExpandVariants(
        List<VariantDto> variants,
        BaseBody? body,
        List<AssetIssue> issues,
        string context)
    {
        if (body is not null)
        {
            var axisX = body.DesignWidth * 0.5f;
            MirrorExpander.ExpandInPlace(
                variants,
                axisX,
                name => body.Skeleton.IndexOfBone(name),
                issues.Add,
                context);
        }

        var built = new List<BuiltVariant>(variants.Count);
        foreach (var variant in variants)
        {
            built.Add(BuildVariant(variant, body, issues, context));
        }

        return built;
    }

    private static BuiltVariant BuildVariant(
        VariantDto variant,
        BaseBody? body,
        List<AssetIssue> issues,
        string context)
    {
        var points = ToPoints(variant.Outline, context, variant.Id, issues);
        var colorSlots = variant.ColorSlots.Count > 0 ? (IReadOnlyList<string>)variant.ColorSlots : [];

        if (body is null || points.Length == 0)
        {
            return new BuiltVariant(
                variant.Id,
                new SkinnedMesh { Rest = points, Bindings = [], Triangles = [], IsClosed = variant.Outline.Closed },
                colorSlots,
                variant.Stroke,
                variant.Opacity);
        }

        // Resolve bone names before binding. The automatic binder indexes the skeleton, so an unknown
        // name would surface as an out-of-range weight rather than as "this variant names a bone that
        // does not exist" — and the latter is the message an asset author can act on.
        var candidateBones = variant.Bones.Count > 0 ? variant.Bones : CollectCandidateBones(body);
        var resolved = new List<string>(candidateBones.Count);
        foreach (var boneName in candidateBones)
        {
            if (body.Skeleton.IndexOfBone(boneName) < 0)
            {
                issues.Add(new AssetIssue(AssetIssueSeverity.Error, "unknown-bone",
                    $"{context}: variant '{variant.Id}' lists bone '{boneName}', which the skeleton does not declare."));
                continue;
            }

            resolved.Add(boneName);
        }

        if (resolved.Count == 0)
        {
            issues.Add(new AssetIssue(AssetIssueSeverity.Error, "variant-without-bones",
                $"{context}: variant '{variant.Id}' has no usable bone to bind to, so it cannot deform."));
            return new BuiltVariant(
                variant.Id,
                new SkinnedMesh { Rest = points, Bindings = [], Triangles = [], IsClosed = variant.Outline.Closed },
                colorSlots,
                variant.Stroke,
                variant.Opacity);
        }

        var mesh = BuildMesh(points, variant, body, resolved, issues, $"{context}: variant '{variant.Id}'");
        return new BuiltVariant(variant.Id, mesh, colorSlots, variant.Stroke, variant.Opacity);
    }

    private static SkinnedMesh BuildMesh(
        Vec2[] points,
        VariantDto variant,
        BaseBody body,
        IReadOnlyList<string> candidateBones,
        List<AssetIssue> issues,
        string context)
    {
        if (variant.Weights is { } authored)
        {
            var bindings = BuildManualBindings(points, authored, body.Skeleton, candidateBones, issues, context);
            if (bindings is not null)
            {
                var tessellation = Tessellator.Triangulate(points, variant.Outline.Closed);
                var manualMesh = new SkinnedMesh
                {
                    Rest = points,
                    Bindings = bindings,
                    IsClosed = variant.Outline.Closed,
                    Triangles = tessellation.Triangles,
                };
                issues.AddRange(manualMesh.Validate(body.Skeleton, context));
                return manualMesh;
            }
        }

        var mesh = AutoBinder.Bind(points, body.Skeleton, variant.Outline.Closed, new AutoBindOptions
        {
            Mode = BindingMode.Envelope,
            CandidateBones = candidateBones,
            // Derive the envelope from the body's own proportions so one threshold works for a chibi
            // base and a realistic one alike.
            Radius = MathF.Max(body.DesignWidth, body.DesignHeight) * 0.2f,
            MaxInfluences = SkinnedMesh.MaxInfluences,
        });

        issues.AddRange(mesh.Validate(body.Skeleton, context));
        return mesh;
    }

    private static SkinBinding[]? BuildManualBindings(
        Vec2[] points,
        WeightsDto weights,
        Skeleton skeleton,
        IReadOnlyList<string> candidateBones,
        List<AssetIssue> issues,
        string context)
    {
        if (weights.Bones.Count != points.Length || weights.Weights.Count != points.Length)
        {
            issues.Add(new AssetIssue(AssetIssueSeverity.Error, "weights-vertex-count",
                $"{context}: manual weights carry {weights.Bones.Count} bone rows and {weights.Weights.Count} " +
                $"weight rows for {points.Length} vertices; the automatic binder was used instead."));
            return null;
        }

        var allowed = new HashSet<string>(candidateBones, StringComparer.Ordinal);
        var bindings = new SkinBinding[points.Length];
        var valid = true;
        for (var vertex = 0; vertex < points.Length; vertex++)
        {
            var names = weights.Bones[vertex];
            var values = weights.Weights[vertex];
            if (names.Count == 0)
            {
                issues.Add(new AssetIssue(AssetIssueSeverity.Error, "weights-empty-row",
                    $"{context}: vertex {vertex} has no bones in its manual weight row."));
                valid = false;
                continue;
            }

            if (names.Count != values.Count)
            {
                issues.Add(new AssetIssue(AssetIssueSeverity.Error, "weights-row-length",
                    $"{context}: vertex {vertex} lists {names.Count} bones but {values.Count} weights."));
                valid = false;
                continue;
            }

            var indices = new int[names.Count];
            for (var influence = 0; influence < names.Count; influence++)
            {
                var boneName = names[influence];
                var boneIndex = skeleton.IndexOfBone(boneName);
                if (boneIndex < 0)
                {
                    issues.Add(new AssetIssue(AssetIssueSeverity.Error, "unknown-weight-bone",
                        $"{context}: vertex {vertex} assigns manual weight to bone '{boneName}', " +
                        "which the skeleton does not declare."));
                    valid = false;
                }
                else if (!allowed.Contains(boneName))
                {
                    issues.Add(new AssetIssue(AssetIssueSeverity.Error, "weight-bone-not-allowed",
                        $"{context}: vertex {vertex} assigns manual weight to bone '{boneName}', " +
                        "which is outside this variant's bone whitelist."));
                    valid = false;
                }

                indices[influence] = boneIndex;
            }

            bindings[vertex] = new SkinBinding
            {
                BoneIndices = indices,
                Weights = [.. values],
            };
        }

        return valid ? bindings : null;
    }

    private static Vec2[] ToPoints(OutlineDto outline, string context, string variantId, List<AssetIssue> issues)
    {
        if (outline.Points.Count % 2 != 0)
        {
            issues.Add(new AssetIssue(AssetIssueSeverity.Error, "outline-odd-arity",
                $"{context}: variant '{variantId}' has an odd number of outline coordinates; " +
                "they are flat x and y pairs, so the last one has no partner."));
        }

        var count = outline.Points.Count / 2;
        var points = new Vec2[count];
        for (var i = 0; i < count; i++)
        {
            points[i] = new Vec2(outline.Points[i * 2], outline.Points[(i * 2) + 1]);
        }

        return points;
    }

    private static LayerAnchor BuildAnchor(LayerDto layer)
        => new()
        {
            AnchorSlot = layer.Anchor,
            Before = !string.Equals(layer.Side, "after", StringComparison.OrdinalIgnoreCase),
            Tiebreak = layer.Tiebreak,
        };

    private static LayerAnchor? BuildOptionalAnchor(LayerDto? layer)
        => layer is null ? null : BuildAnchor(layer);

    private static List<string> CollectCandidateBones(BaseBody body)
    {
        var names = new List<string>(body.Skeleton.Bones.Count);
        foreach (var bone in body.Skeleton.Bones)
        {
            names.Add(bone.Name);
        }

        return names;
    }

    private static void AddVariant(
        BaseBody body,
        string slotName,
        List<VariantDto> allVariants,
        VariantDto variant,
        List<AssetIssue> issues,
        string context)
    {
        if (body.FindRenderable(variant.Id) is not null)
        {
            issues.Add(new AssetIssue(AssetIssueSeverity.Error, "duplicate-variant-id",
                $"{context}: variant id '{variant.Id}' is already used; identifiers must be unique across " +
                "the whole asset because save data refers to them."));
            return;
        }

        var built = BuildVariant(variant, body, issues, context);
        body.AddRenderable(new Renderable
        {
            Id = variant.Id,
            SlotName = slotName,
            Mesh = built.Mesh,
            ColorSlotNames = built.ColorSlotNames,
            Tags = variant.Tags,
            StrokeEnabled = built.StrokeEnabled,
            Opacity = built.Opacity,
        });
    }

    private static void ValidateVariants(BaseBody body, Wardrobe wardrobe, List<AssetIssue> issues)
    {
        foreach (var renderable in body.Renderables)
        {
            issues.AddRange(renderable.Mesh.Validate(body.Skeleton, $"{body.Name}: '{renderable.Id}'"));
        }

        foreach (var item in wardrobe.All)
        {
            issues.AddRange(item.Mesh.Validate(body.Skeleton, $"item '{item.Id}'"));
        }
    }

    private static void NormalizeNulls(DollFileDto file, List<AssetIssue> issues)
    {
        var context = string.IsNullOrWhiteSpace(file.Name) ? "Doll" : file.Name;
        file.Name = context;
        file.Items = NonNullList(file.Items, $"{context}: 'items'", issues);
        file.Palette = NonNullList(file.Palette, $"{context}: 'palette'", issues);
        foreach (var item in file.Items)
        {
            item.Id ??= string.Empty;
            item.Slot ??= string.Empty;
            item.Tags = NormalizeStrings(item.Tags, $"{context}: item '{item.Id}' tags", issues);
            item.Variants = NormalizeVariants(item.Variants, $"{context}: item '{item.Id}' variants", issues);
        }

        foreach (var entry in file.Palette)
        {
            entry.Name ??= string.Empty;
            entry.Color ??= "#ffffff";
        }

        if (file.Body is not { } body)
        {
            return;
        }

        body.Bones = NonNullList(body.Bones, $"{context}: body 'bones'", issues);
        body.Joints = NonNullList(body.Joints, $"{context}: body 'joints'", issues);
        body.BodyParams = NonNullList(body.BodyParams, $"{context}: body 'bodyParams'", issues);
        body.BodyParamRules = NonNullList(body.BodyParamRules, $"{context}: body 'bodyParamRules'", issues);
        body.BodySlots = NonNullList(body.BodySlots, $"{context}: body 'bodySlots'", issues);
        body.GarmentSlots = NonNullList(body.GarmentSlots, $"{context}: body 'garmentSlots'", issues);

        foreach (var bone in body.Bones)
        {
            bone.Name ??= string.Empty;
            bone.Head = NormalizeNumbers(bone.Head, $"{context}: bone '{bone.Name}' head", issues);
            bone.Tail = NormalizeNumbers(bone.Tail, $"{context}: bone '{bone.Name}' tail", issues);
        }

        foreach (var joint in body.Joints)
        {
            joint.Name ??= string.Empty;
            joint.Bone ??= string.Empty;
            joint.Dof ??= "all";
            joint.At = NormalizeNumbers(joint.At, $"{context}: joint '{joint.Name}' at", issues);
        }

        foreach (var parameter in body.BodyParams)
        {
            parameter.Name ??= string.Empty;
        }

        foreach (var rule in body.BodyParamRules)
        {
            rule.Param ??= string.Empty;
            rule.Bone ??= string.Empty;
            rule.Kind ??= "scaleX";
        }

        foreach (var slot in body.BodySlots)
        {
            slot.Name ??= string.Empty;
            slot.Tags = NormalizeStrings(slot.Tags, $"{context}: body slot '{slot.Name}' tags", issues);
            slot.Variants = NormalizeVariants(slot.Variants, $"{context}: body slot '{slot.Name}' variants", issues);
            if (slot.Layer is { } layer)
            {
                NormalizeLayer(layer, $"{context}: body slot '{slot.Name}' layer", issues);
            }
        }

        foreach (var slot in body.GarmentSlots)
        {
            slot.Name ??= string.Empty;
            slot.Hide = NormalizeStrings(slot.Hide, $"{context}: garment slot '{slot.Name}' hide", issues);
            slot.Cover = NormalizeStrings(slot.Cover, $"{context}: garment slot '{slot.Name}' cover", issues);
            if (slot.Layer is { } layer)
            {
                NormalizeLayer(layer, $"{context}: garment slot '{slot.Name}' layer", issues);
            }
        }
    }

    private static List<VariantDto> NormalizeVariants(
        List<VariantDto>? variants, string context, List<AssetIssue> issues)
    {
        variants = NonNullList(variants, context, issues);
        foreach (var variant in variants)
        {
            variant.Id ??= string.Empty;
            variant.Bones = NormalizeStrings(variant.Bones, $"{context}: variant '{variant.Id}' bones", issues);
            variant.ColorSlots = NormalizeStrings(
                variant.ColorSlots, $"{context}: variant '{variant.Id}' colorSlots", issues);
            variant.Tags = NormalizeStrings(variant.Tags, $"{context}: variant '{variant.Id}' tags", issues);

            if (variant.Outline is null)
            {
                issues.Add(new AssetIssue(AssetIssueSeverity.Error, "null-object",
                    $"{context}: variant '{variant.Id}' outline is null; it was treated as empty."));
                variant.Outline = new OutlineDto();
            }
            else
            {
                variant.Outline.Points = NormalizeNumbers(
                    variant.Outline.Points, $"{context}: variant '{variant.Id}' outline points", issues);
            }

            if (variant.Weights is not { } weights)
            {
                continue;
            }

            weights.Bones = NormalizeStringRows(weights.Bones, $"{context}: variant '{variant.Id}' weight bones", issues);
            weights.Weights = NormalizeFloatRows(weights.Weights, $"{context}: variant '{variant.Id}' weights", issues);
        }

        return variants;
    }

    private static void NormalizeLayer(LayerDto layer, string context, List<AssetIssue> issues)
    {
        if (layer.Anchor is null)
        {
            issues.Add(new AssetIssue(AssetIssueSeverity.Error, "null-collection",
                $"{context}.anchor is null; treated as an empty anchor name."));
            layer.Anchor = string.Empty;
        }

        layer.Side ??= "after";
    }

    private static List<T> NonNullList<T>(List<T>? items, string context, List<AssetIssue> issues)
        where T : class
    {
        if (items is null)
        {
            issues.Add(new AssetIssue(AssetIssueSeverity.Error, "null-collection",
                $"{context} is null; treated as an empty list."));
            return [];
        }

        for (var index = items.Count - 1; index >= 0; index--)
        {
            if (items[index] is null)
            {
                issues.Add(new AssetIssue(AssetIssueSeverity.Error, "null-entry",
                    $"{context}[{index}] is null; the entry was skipped."));
                items.RemoveAt(index);
            }
        }

        return items;
    }

    private static List<float> NormalizeNumbers(List<float>? values, string context, List<AssetIssue> issues)
    {
        if (values is not null)
        {
            return values;
        }

        issues.Add(new AssetIssue(AssetIssueSeverity.Error, "null-collection",
            $"{context} is null; treated as an empty list."));
        return [];
    }

    private static List<string> NormalizeStrings(List<string>? values, string context, List<AssetIssue> issues)
    {
        if (values is not null)
        {
            for (var index = 0; index < values.Count; index++)
            {
                if (values[index] is null)
                {
                    issues.Add(new AssetIssue(AssetIssueSeverity.Error, "null-entry",
                        $"{context}[{index}] is null; it was treated as an empty name."));
                    values[index] = string.Empty;
                }
            }

            return values;
        }

        issues.Add(new AssetIssue(AssetIssueSeverity.Error, "null-collection",
            $"{context} is null; treated as an empty list."));
        return [];
    }

    private static List<List<string>> NormalizeStringRows(
        List<List<string>>? rows, string context, List<AssetIssue> issues)
    {
        if (rows is null)
        {
            issues.Add(new AssetIssue(AssetIssueSeverity.Error, "null-collection",
                $"{context} is null; treated as an empty list."));
            return [];
        }

        for (var index = 0; index < rows.Count; index++)
        {
            if (rows[index] is null)
            {
                issues.Add(new AssetIssue(AssetIssueSeverity.Error, "null-collection",
                    $"{context}[{index}] is null; treated as an empty row."));
                rows[index] = [];
                continue;
            }

            rows[index] = NormalizeStrings(rows[index], $"{context}[{index}]", issues);
        }

        return rows;
    }

    private static List<List<float>> NormalizeFloatRows(
        List<List<float>>? rows, string context, List<AssetIssue> issues)
    {
        if (rows is null)
        {
            issues.Add(new AssetIssue(AssetIssueSeverity.Error, "null-collection",
                $"{context} is null; treated as an empty list."));
            return [];
        }

        for (var index = 0; index < rows.Count; index++)
        {
            if (rows[index] is null)
            {
                issues.Add(new AssetIssue(AssetIssueSeverity.Error, "null-collection",
                    $"{context}[{index}] is null; treated as an empty row."));
                rows[index] = [];
            }
        }

        return rows;
    }

    private static bool HasError(IReadOnlyList<AssetIssue> issues)
    {
        foreach (var issue in issues)
        {
            if (issue.Severity == AssetIssueSeverity.Error)
            {
                return true;
            }
        }

        return false;
    }
}
