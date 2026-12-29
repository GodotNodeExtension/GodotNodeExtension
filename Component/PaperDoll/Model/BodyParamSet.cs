using System;
using System.Collections.Generic;

namespace GodotNodeExtension.Component.PaperDoll.Model;

/// <summary>How a body parameter drives the bone it affects.</summary>
public enum BodyParamKind
{
    /// <summary>Scales the bone's influence along x, around the bone head.</summary>
    ScaleX,

    /// <summary>Scales along y, around the bone head.</summary>
    ScaleY,

    /// <summary>Uniform scale around the bone head.</summary>
    Scale,

    /// <summary>Translates the bone along x, in design units per unit of parameter delta.</summary>
    TranslateX,

    /// <summary>Translates the bone along y, in design units per unit of parameter delta.</summary>
    TranslateY,
}

/// <summary>One body-shape slider and the bones it drives.</summary>
/// <remarks>
/// Body shape runs through the same skeleton as the pose rather than through a separate table of
/// display-object properties. That is what makes shape and pose compose for free: a bone carries
/// <see cref="Bone.LocalDeform"/> for shape and <see cref="Bone.LocalPose"/> for pose, and
/// <see cref="Skeleton.Solve"/> applies both in a single pass. A child bone inherits its parent's
/// shape change automatically, so a thicker thigh does not need a second rule for the shin.
/// </remarks>
public sealed class BodyParamDef
{
    /// <summary>The parameter's unique name, used by <see cref="BodyParamSet"/> and by save data.</summary>
    public required string Name { get; init; }

    /// <summary>The smallest value the slider can take.</summary>
    public float Min { get; init; }

    /// <summary>The largest value the slider can take.</summary>
    public float Max { get; init; } = 1f;

    /// <summary>The value used when the parameter is unset.</summary>
    public float Default { get; init; }
}

/// <summary>One rule connecting a body parameter to a bone transform.</summary>
public sealed class BodyParamRule
{
    /// <summary>The parameter that drives this rule.</summary>
    public required string ParamName { get; init; }

    /// <summary>The bone this rule drives.</summary>
    public required string BoneName { get; init; }

    /// <summary>Which transform component the parameter changes.</summary>
    public required BodyParamKind Kind { get; init; }

    /// <summary>The transform value when the parameter is at its minimum.</summary>
    public required float AtMin { get; init; }

    /// <summary>The transform value when the parameter is at its maximum.</summary>
    public required float AtMax { get; init; }

    /// <summary>Interpolates the transform value for a parameter value.</summary>
    /// <param name="value">The current parameter value.</param>
    /// <param name="definition">The parameter definition supplying the range.</param>
    /// <returns>The interpolated transform value.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="definition"/> is null.</exception>
    public float Evaluate(float value, BodyParamDef definition)
    {
        ArgumentNullException.ThrowIfNull(definition);
        var span = definition.Max - definition.Min;
        if (MathF.Abs(span) < 1e-9f)
        {
            return AtMin;
        }

        var t = Math.Clamp((value - definition.Min) / span, 0f, 1f);
        return AtMin + ((AtMax - AtMin) * t);
    }
}

/// <summary>
/// The current values of the body-shape sliders, and the code that turns them into per-bone
/// <see cref="Bone.LocalDeform"/> transforms.
/// </summary>
public sealed class BodyParamSet
{
    private readonly Dictionary<string, BodyParamDef> _definitions = new(StringComparer.Ordinal);
    private readonly Dictionary<string, float> _values = new(StringComparer.Ordinal);
    private readonly List<BodyParamRule> _rules = [];

    /// <summary>The declared parameters.</summary>
    public IReadOnlyCollection<BodyParamDef> Definitions => _definitions.Values;

    /// <summary>The rules that map parameters onto bones.</summary>
    public IReadOnlyList<BodyParamRule> Rules => _rules;

    /// <summary>Declares a parameter. A later declaration with the same name replaces the earlier one.</summary>
    /// <param name="definition">The parameter definition.</param>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="definition"/> is null.</exception>
    public void Declare(BodyParamDef definition)
    {
        ArgumentNullException.ThrowIfNull(definition);
        _definitions[definition.Name] = definition;
        if (!_values.ContainsKey(definition.Name))
        {
            _values[definition.Name] = definition.Default;
        }
    }

    /// <summary>Adds a rule driving a bone from a parameter.</summary>
    /// <param name="rule">The rule to add.</param>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="rule"/> is null.</exception>
    public void AddRule(BodyParamRule rule)
    {
        ArgumentNullException.ThrowIfNull(rule);
        _rules.Add(rule);
    }

    /// <summary>Gets a parameter value, or the definition's default when unset.</summary>
    /// <param name="name">The parameter name.</param>
    /// <returns>The current value.</returns>
    public float Get(string name)
        => _values.TryGetValue(name, out var value) ? value
            : _definitions.TryGetValue(name, out var definition) ? definition.Default
            : 0f;

    /// <summary>
    /// Sets a parameter value, clamped to its declared range. Values are stored rather than applied;
    /// call <see cref="Apply"/> to push them into the skeleton.
    /// </summary>
    /// <param name="name">The parameter name.</param>
    /// <param name="value">The requested value.</param>
    /// <returns>True when the parameter is declared and the value was stored.</returns>
    public bool Set(string name, float value)
    {
        if (!_definitions.TryGetValue(name, out var definition))
        {
            return false;
        }

        _values[name] = Math.Clamp(value, definition.Min, definition.Max);
        return true;
    }

    /// <summary>Resets every parameter to its declared default.</summary>
    public void ResetToDefaults()
    {
        foreach (var (name, definition) in _definitions)
        {
            _values[name] = definition.Default;
        }
    }

    /// <summary>Removes every declared parameter, value and rule.</summary>
    public void Clear()
    {
        _definitions.Clear();
        _values.Clear();
        _rules.Clear();
    }

    /// <summary>
    /// Writes the current parameter values into the affected bones' <see cref="Bone.LocalDeform"/>,
    /// replacing any previous shape contribution. Rules targeting the same bone compose in
    /// declaration order, so a bone can be widened and lengthened by two separate sliders.
    /// </summary>
    /// <param name="skeleton">The skeleton to update.</param>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="skeleton"/> is null.</exception>
    public void Apply(Skeleton skeleton)
    {
        ArgumentNullException.ThrowIfNull(skeleton);

        foreach (var bone in skeleton.Bones)
        {
            bone.LocalDeform = Affine2.Identity;
        }

        foreach (var rule in _rules)
        {
            if (!_definitions.TryGetValue(rule.ParamName, out var definition))
            {
                continue;
            }

            var bone = skeleton.FindBone(rule.BoneName);
            if (bone is null)
            {
                continue;
            }

            var value = rule.Evaluate(Get(rule.ParamName), definition);
            // Shape deltas share LocalPose's local convention: the bone head is the local origin, so a
            // scale pivots at the head with no pivot term, and +y runs along the bone, so scaleY changes
            // the bone's length while scaleX changes its thickness. Writing a world-space transform here
            // instead is what made a height slider fold the whole figure onto the origin.
            var delta = rule.Kind switch
            {
                BodyParamKind.ScaleX => Affine2.Scale(value, 1f),
                BodyParamKind.ScaleY => Affine2.Scale(1f, value),
                BodyParamKind.Scale => Affine2.Scale(value, value),
                BodyParamKind.TranslateX => Affine2.Translation(value, 0f),
                BodyParamKind.TranslateY => Affine2.Translation(0f, value),
                _ => Affine2.Identity,
            };

            bone.LocalDeform = bone.LocalDeform.Multiply(delta);
        }
    }

    /// <summary>Validates that every rule targets a declared parameter and an existing bone.</summary>
    /// <param name="skeleton">The skeleton the rules will be applied to.</param>
    /// <param name="context">A name used in messages, normally the asset name.</param>
    /// <returns>The findings; empty when the parameter set is well formed.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="skeleton"/> is null.</exception>
    public IReadOnlyList<AssetIssue> Validate(Skeleton skeleton, string context)
    {
        ArgumentNullException.ThrowIfNull(skeleton);
        var issues = new List<AssetIssue>();
        foreach (var rule in _rules)
        {
            if (!_definitions.ContainsKey(rule.ParamName))
            {
                issues.Add(new AssetIssue(AssetIssueSeverity.Error, "unknown-body-param",
                    $"{context}: a rule references body parameter '{rule.ParamName}', which is not declared."));
            }

            var bone = skeleton.FindBone(rule.BoneName);
            if (bone is null)
            {
                issues.Add(new AssetIssue(AssetIssueSeverity.Error, "unknown-body-param-bone",
                    $"{context}: body parameter '{rule.ParamName}' targets bone '{rule.BoneName}', which does not exist."));
            }
            else if (!bone.IsDeformer)
            {
                issues.Add(new AssetIssue(AssetIssueSeverity.Warning, "non-deformer-bone",
                    $"{context}: body parameter '{rule.ParamName}' targets bone '{rule.BoneName}', which is not marked as a deformer."));
            }

            // Positivity belongs to scale factors only. A translation that moves towards the negative
            // axis is legitimate (and its symmetric endpoints necessarily include a non-positive value).
            var isScale = rule.Kind is BodyParamKind.ScaleX or BodyParamKind.ScaleY or BodyParamKind.Scale;
            if (isScale && (rule.AtMin <= 0f || rule.AtMax <= 0f || rule.AtMin + rule.AtMax <= 0f))
            {
                issues.Add(new AssetIssue(AssetIssueSeverity.Error, "degenerate-body-param",
                    $"{context}: body parameter '{rule.ParamName}' on bone '{rule.BoneName}' has non-positive endpoints ({rule.AtMin}, {rule.AtMax})."));
            }

            // The declared default has to reproduce the rest pose. The rule is evaluated at that value;
            // asymmetric slider ranges are fine as long as their interpolation still reaches identity
            // there. Otherwise the doll is already deformed when the asset loads.
            if (_definitions.TryGetValue(rule.ParamName, out var definition))
            {
                var atDefault = rule.Evaluate(definition.Default, definition);
                var expected = rule.Kind is BodyParamKind.TranslateX or BodyParamKind.TranslateY ? 0f : 1f;
                if (MathF.Abs(atDefault - expected) > 1e-4f)
                {
                    issues.Add(new AssetIssue(AssetIssueSeverity.Error, "param-default-not-identity",
                        $"{context}: body parameter '{definition.Name}' puts bone '{rule.BoneName}' at {atDefault} " +
                        $"when it holds its default {definition.Default}, but {expected} would leave the doll at " +
                        $"its rest pose. Make the rule evaluate to {expected} at that default."));
                }
            }
        }

        foreach (var definition in _definitions.Values)
        {
            if (definition.Max <= definition.Min)
            {
                issues.Add(new AssetIssue(AssetIssueSeverity.Error, "body-param-range",
                    $"{context}: body parameter '{definition.Name}' has max {definition.Max} not greater than min {definition.Min}."));
            }

            if (definition.Default < definition.Min || definition.Default > definition.Max)
            {
                issues.Add(new AssetIssue(AssetIssueSeverity.Error, "body-param-default",
                    $"{context}: body parameter '{definition.Name}' has default {definition.Default} outside its range {definition.Min}..{definition.Max}."));
            }
        }

        return issues;
    }
}
