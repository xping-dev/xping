// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Text.Json;
using Xping.Analyzers.CSharp.Assertions;
using Xping.Core.Facts;

namespace Xping.Analyzers.CSharp.Skips;

/// <summary>
/// The skip table (Spec 015 §4), read from the embedded <c>Skips/skips.json</c> and validated
/// (§4.5). A broken table is a bug, so it throws rather than reporting.
/// </summary>
internal sealed class SkipPatterns
{
    private static readonly Lazy<SkipPatterns> Embedded = new(LoadEmbedded);

    private static readonly HashSet<string> RootFields = new(StringComparer.Ordinal) { "versions", "rows" };

    private static readonly HashSet<string> RowFields = new(StringComparer.Ordinal)
    {
        "id", "how", "kind", "framework", "attributes", "member", "on", "scope", "conditional", "params", "properties",
        "value", "none", "modifies", "throws",
    };

    private static readonly HashSet<string> ParamFields = new(StringComparer.Ordinal) { "names", "value", "optional", "params", "accepts" };

    private static readonly HashSet<string> PropertyFields = new(StringComparer.Ordinal) { "name", "value" };

    private readonly Dictionary<(SkipKind Kind, string Member), List<SkipRow>> _byMember = [];

    private SkipPatterns(IReadOnlyList<SkipRow> rows)
    {
        Rows = rows;
        foreach (SkipRow row in rows)
        {
            if (!_byMember.TryGetValue((row.Kind, row.Member), out List<SkipRow>? list))
                _byMember[(row.Kind, row.Member)] = list = [];
            list.Add(row);
        }
    }

    /// <summary>The embedded table.</summary>
    public static SkipPatterns Default => Embedded.Value;

    /// <summary>Every row, in table order.</summary>
    public IReadOnlyList<SkipRow> Rows { get; }

    /// <summary>The rows of one kind and member, in table order.</summary>
    /// <param name="kind">The kind.</param>
    /// <param name="member">The member (§4.2).</param>
    /// <returns>The rows; empty when none.</returns>
    public IReadOnlyList<SkipRow> Of(SkipKind kind, string member) =>
        _byMember.TryGetValue((kind, member), out List<SkipRow>? rows) ? rows : [];

    /// <summary>The rows of one kind, in table order.</summary>
    /// <param name="kind">The kind.</param>
    /// <returns>The rows.</returns>
    public IEnumerable<SkipRow> Of(SkipKind kind) => Rows.Where(r => r.Kind == kind);

    /// <summary>Parses and validates a table (§4.5).</summary>
    /// <param name="json">The table's JSON.</param>
    /// <returns>The table.</returns>
    /// <exception cref="InvalidDataException">The table breaks a rule of §4.5.</exception>
    public static SkipPatterns Parse(string json)
    {
        ArgumentNullException.ThrowIfNull(json);
        try
        {
            using JsonDocument document = JsonDocument.Parse(json);
            JsonElement root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object
                || !root.TryGetProperty("rows", out JsonElement rowsElement)
                || rowsElement.ValueKind != JsonValueKind.Array)
            {
                throw Invalid("the table has no \"rows\" array");
            }

            foreach (JsonProperty property in root.EnumerateObject())
            {
                if (!RootFields.Contains(property.Name))
                    throw Invalid($"unknown field \"{property.Name}\"");
            }

            List<SkipRow> rows = [.. rowsElement.EnumerateArray().Select(Row)];
            Validate(rows);
            return new SkipPatterns(rows);
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException or KeyNotFoundException)
        {
            throw new InvalidDataException("The skip table is not valid: " + e.Message, e);
        }
    }

    private static SkipPatterns LoadEmbedded()
    {
        const string name = "Xping.Analyzers.CSharp.Skips.skips.json";
        using Stream stream = typeof(SkipPatterns).Assembly.GetManifestResourceStream(name)
            ?? throw new InvalidOperationException($"{name} is not embedded.");
        using StreamReader reader = new(stream);
        return Parse(reader.ReadToEnd());
    }

    private static SkipRow Row(JsonElement row)
    {
        if (row.ValueKind != JsonValueKind.Object)
            throw Invalid("a row is not an object");
        foreach (JsonProperty property in row.EnumerateObject())
        {
            if (!RowFields.Contains(property.Name))
                throw Invalid($"unknown field \"{property.Name}\"");
        }

        string id = Required(row, "id");
        string kindText = Required(row, "kind");
        SkipKind kind = kindText switch
        {
            "attribute" => SkipKind.Attribute,
            "namedArgument" => SkipKind.NamedArgument,
            "staticCall" => SkipKind.StaticCall,
            "throw" => SkipKind.Throw,
            _ => throw Invalid($"{id}: unknown kind \"{kindText}\""),
        };

        SkipHow? how = row.TryGetProperty("how", out JsonElement howElement)
            ? howElement.GetString() switch
            {
                "attribute" => SkipHow.Attribute,
                "explicit" => SkipHow.Explicit,
                "runtime" => SkipHow.Runtime,
                "inconclusive" => SkipHow.Inconclusive,
                var other => throw Invalid($"{id}: unknown how \"{other}\""),
            }
            : null;

        HashSet<SkipTarget> on = [];
        if (row.TryGetProperty("on", out JsonElement onElement))
        {
            foreach (string target in Strings(onElement))
            {
                on.Add(target switch
                {
                    "method" => SkipTarget.Method,
                    "class" => SkipTarget.Class,
                    _ => throw Invalid($"{id}: unknown \"on\" value \"{target}\""),
                });
            }
        }
        else
        {
            on.Add(SkipTarget.Method);
        }

        bool cases = row.TryGetProperty("scope", out JsonElement scope) && scope.GetString() switch
        {
            "test" => false,
            "cases" => true,
            var other => throw Invalid($"{id}: unknown scope \"{other}\""),
        };

        NoneValues none = NoneValues.None;
        bool hasNone = row.TryGetProperty("none", out JsonElement noneElement);
        if (hasNone)
        {
            foreach (string folded in Strings(noneElement))
            {
                none |= folded switch
                {
                    "null" => NoneValues.Null,
                    "empty" => NoneValues.Empty,
                    _ => throw Invalid($"{id}: unknown none value \"{folded}\""),
                };
            }
        }

        return new SkipRow
        {
            Id = id,
            How = how,
            Kind = kind,
            Framework = row.TryGetProperty("framework", out JsonElement framework) ? framework.GetString() : null,
            Attributes = row.TryGetProperty("attributes", out JsonElement attributes)
                ? new HashSet<string>(Strings(attributes), StringComparer.Ordinal)
                : null,
            Member = row.TryGetProperty("member", out JsonElement member) && member.GetString() is { Length: > 0 } text ? text : null!,
            On = on,
            Cases = cases,
            Conditional = row.TryGetProperty("conditional", out JsonElement conditional) && conditional.GetBoolean(),
            Parameters = row.TryGetProperty("params", out JsonElement parameters)
                ? [.. parameters.EnumerateArray().Select(p => Parameter(id, p))]
                : null,
            Properties = row.TryGetProperty("properties", out JsonElement properties)
                ? [.. properties.EnumerateArray().Select(p => Property(id, p))]
                : [],
            Value = row.TryGetProperty("value", out JsonElement value) ? Value(id, value) : null,
            None = none,
            HasNone = hasNone,
            Modifies = row.TryGetProperty("modifies", out JsonElement modifies)
                ? new HashSet<string>(Strings(modifies), StringComparer.Ordinal)
                : null,
            Throws = row.TryGetProperty("throws", out JsonElement throws)
                ? new HashSet<string>(Strings(throws), StringComparer.Ordinal)
                : null,
        };
    }

    private static SkipParameter Parameter(string id, JsonElement parameter)
    {
        if (parameter.ValueKind != JsonValueKind.Object)
            throw Invalid($"{id}: a parameter is not an object");
        foreach (JsonProperty property in parameter.EnumerateObject())
        {
            if (!ParamFields.Contains(property.Name))
                throw Invalid($"{id}: unknown parameter field \"{property.Name}\"");
        }

        List<string> names = parameter.TryGetProperty("names", out JsonElement namesElement) ? [.. Strings(namesElement)] : [];
        if (names.Count == 0)
            throw Invalid($"{id}: a parameter has no names");

        HashSet<ArgumentClass> accepts = parameter.TryGetProperty("accepts", out JsonElement acceptsElement)
            ? [.. Strings(acceptsElement).Select(c => ArgumentClassOf(id, c))]
            : [.. Enum.GetValues<ArgumentClass>()];
        if (accepts.Count == 0)
            throw Invalid($"{id}: a parameter accepts nothing");

        return new SkipParameter(
            names,
            parameter.TryGetProperty("value", out JsonElement value) ? Value(id, value) : throw Invalid($"{id}: a parameter has no value"),
            parameter.TryGetProperty("optional", out JsonElement optional) && optional.GetBoolean(),
            parameter.TryGetProperty("params", out JsonElement isParams) && isParams.GetBoolean(),
            accepts);
    }

    private static SkipProperty Property(string id, JsonElement property)
    {
        if (property.ValueKind != JsonValueKind.Object)
            throw Invalid($"{id}: a property is not an object");
        foreach (JsonProperty field in property.EnumerateObject())
        {
            if (!PropertyFields.Contains(field.Name))
                throw Invalid($"{id}: unknown property field \"{field.Name}\"");
        }

        return new SkipProperty(
            Required(property, "name"),
            property.TryGetProperty("value", out JsonElement value) ? Value(id, value) : throw Invalid($"{id}: a property has no value"));
    }

    private static SkipValue Value(string id, JsonElement value) => value.GetString() switch
    {
        "reason" => SkipValue.Reason,
        "reasonOnly" => SkipValue.ReasonOnly,
        "flag" => SkipValue.Flag,
        "skipWhenTrue" => SkipValue.SkipWhenTrue,
        "skipWhenFalse" => SkipValue.SkipWhenFalse,
        "makesConditional" => SkipValue.MakesConditional,
        "ignored" => SkipValue.Ignored,
        var other => throw Invalid($"{id}: unknown value \"{other}\""),
    };

    // Spec 013 §5.3's classes, in their JSON form (camelCase).
    private static ArgumentClass ArgumentClassOf(string id, string text) =>
        text.Length > 0
        && char.IsLower(text[0])
        && Enum.TryParse(char.ToUpperInvariant(text[0]) + text[1..], ignoreCase: false, out ArgumentClass parsed)
        && Enum.IsDefined(parsed)
            ? parsed
            : throw Invalid($"{id}: unknown argument class \"{text}\"");

    private static void Validate(List<SkipRow> rows)
    {
        HashSet<string> ids = new(StringComparer.Ordinal);
        foreach (SkipRow row in rows)
        {
            if (!ids.Add(row.Id))
                throw Invalid($"two rows share the id \"{row.Id}\"");
            if (row.Framework is null)
                throw Invalid($"{row.Id}: a row names its framework");
            if (row.Member is null)
                throw Invalid($"{row.Id}: a row has no member");

            Shape(row);

            if (row.HasNone && !row.Values.Contains(SkipValue.Reason))
                throw Invalid($"{row.Id}: none is set without a reason value");

            if (row.IsModifier)
            {
                if (row.Kind != SkipKind.NamedArgument)
                    throw Invalid($"{row.Id}: a modifier row is a namedArgument row");
                if (row.Modifies is not { Count: > 0 })
                    throw Invalid($"{row.Id}: a modifier row names what it modifies");
                foreach (string target in row.Modifies)
                {
                    if (!rows.Any(r => r.Kind == SkipKind.NamedArgument && !r.IsModifier && r.Framework == row.Framework && r.Member == target))
                        throw Invalid($"{row.Id}: no namedArgument row of {row.Framework} has the member \"{target}\"");
                }
            }
            else if (row.Modifies is not null)
            {
                throw Invalid($"{row.Id}: a row with how modifies nothing");
            }
        }

        for (int i = 0; i < rows.Count; i++)
        {
            for (int j = i + 1; j < rows.Count; j++)
            {
                SkipRow a = rows[i];
                SkipRow b = rows[j];
                if (a.Kind is SkipKind.StaticCall or SkipKind.Throw
                    && a.Kind == b.Kind
                    && string.Equals(a.Member, b.Member, StringComparison.Ordinal)
                    && string.Equals(a.Framework, b.Framework, StringComparison.Ordinal)
                    && CanBindTheSameCall(a, b))
                {
                    throw Invalid($"{a.Id} and {b.Id} can bind the same call");
                }
            }
        }
    }

    // The fields each kind has and hasn't (§4.2, §4.5).
    private static void Shape(SkipRow row)
    {
        switch (row.Kind)
        {
            case SkipKind.NamedArgument:
                if (row.Attributes is not { Count: > 0 })
                    throw Invalid($"{row.Id}: a namedArgument row lists its attributes");
                if (row.Parameters is not null)
                    throw Invalid($"{row.Id}: a namedArgument row has no params");
                if (row.Value is not { } value)
                    throw Invalid($"{row.Id}: a namedArgument row has a value");
                if (row.How is not null && value is SkipValue.ReasonOnly or SkipValue.Ignored)
                    throw Invalid($"{row.Id}: a namedArgument row with how can't have a {value} value");
                break;
            case SkipKind.Attribute:
                if (row.Attributes is not null || row.Value is not null || row.Throws is not null)
                    throw Invalid($"{row.Id}: an attribute row has no attributes, value or throws");
                break;
            case SkipKind.StaticCall:
            case SkipKind.Throw:
                if (row.Attributes is not null || row.Value is not null || row.Properties.Count > 0)
                    throw Invalid($"{row.Id}: a {row.Kind} row has no attributes, value or properties");
                if (row.Throws is not { Count: > 0 })
                    throw Invalid($"{row.Id}: a {row.Kind} row lists what it throws");
                break;
        }

        if (row.Kind != SkipKind.NamedArgument && row.How is null)
            throw Invalid($"{row.Id}: a modifier row is a namedArgument row");
        if (row.Kind is SkipKind.StaticCall or SkipKind.Throw && row.On.Contains(SkipTarget.Class))
            throw Invalid($"{row.Id}: a {row.Kind} row is read in the body only");
    }

    // §4.5: their argument-count ranges overlap, and at every position both can bind, their
    // accepts overlap.
    private static bool CanBindTheSameCall(SkipRow a, SkipRow b)
    {
        if (a.MinArguments > b.MaxArguments || b.MinArguments > a.MaxArguments)
            return false;

        int positions = Math.Min(Math.Min(a.MaxArguments, b.MaxArguments), Math.Max(a.ParameterList.Count, b.ParameterList.Count));
        for (int p = 0; p < positions; p++)
        {
            if (a.At(p) is not { } x || b.At(p) is not { } y)
                continue;
            if (!x.Accepts.Overlaps(y.Accepts))
                return false;
        }

        return true;
    }

    private static string Required(JsonElement element, string name) =>
        element.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.String && value.GetString() is { Length: > 0 } text
            ? text
            : throw Invalid($"a row, parameter or property has no \"{name}\"");

    private static IEnumerable<string> Strings(JsonElement array) =>
        array.EnumerateArray().Select(e => e.GetString() ?? throw Invalid("a list holds a non-string"));

    private static InvalidDataException Invalid(string message) => new("The skip table is not valid: " + message);
}

/// <summary>A row's <c>kind</c> (§4.2).</summary>
internal enum SkipKind
{
    /// <summary>An attribute named <c>member</c>.</summary>
    Attribute,

    /// <summary>The named argument <c>member</c> on an attribute the row lists.</summary>
    NamedArgument,

    /// <summary><c>T.M(…)</c>, <c>T</c> by type name.</summary>
    StaticCall,

    /// <summary><c>throw new T(…)</c> or <c>throw T.M(…)</c>.</summary>
    Throw,
}

/// <summary>Where an attribute or named argument row is read (§4.2).</summary>
internal enum SkipTarget
{
    /// <summary>On the test method.</summary>
    Method,

    /// <summary>On the class that declares the test.</summary>
    Class,
}

/// <summary>What an argument means (§4.3).</summary>
internal enum SkipValue
{
    /// <summary>The reason; a row with <c>none</c> gives no skip for those values.</summary>
    Reason,

    /// <summary>The reason, but no skip alone.</summary>
    ReasonOnly,

    /// <summary>A <c>bool</c>: a skip when it folds to <c>true</c>.</summary>
    Flag,

    /// <summary>A condition that skips when true.</summary>
    SkipWhenTrue,

    /// <summary>A condition that skips when false.</summary>
    SkipWhenFalse,

    /// <summary>Makes the skip conditional when present and not <c>null</c>.</summary>
    MakesConditional,

    /// <summary>Doesn't matter.</summary>
    Ignored,
}

/// <summary>Folded values that mean "not skipped" (§4.2's <c>none</c>).</summary>
[Flags]
internal enum NoneValues
{
    /// <summary>None.</summary>
    None = 0,

    /// <summary><c>null</c>.</summary>
    Null = 1,

    /// <summary><c>""</c>.</summary>
    Empty = 2,
}

/// <summary>One parameter of a row (§4.2).</summary>
/// <param name="Names">Every name the overloads give this position.</param>
/// <param name="Value">What its argument means.</param>
/// <param name="Optional">Whether it may be left out.</param>
/// <param name="IsParams">A <c>params</c> array: every remaining positional argument, zero or more.</param>
/// <param name="Accepts">The argument classes it binds (Spec 013 §5.3).</param>
internal sealed record SkipParameter(IReadOnlyList<string> Names, SkipValue Value, bool Optional, bool IsParams, IReadOnlySet<ArgumentClass> Accepts);

/// <summary>A named property argument an attribute row reads (§4.2).</summary>
/// <param name="Name">The property.</param>
/// <param name="Value">What its argument means.</param>
internal sealed record SkipProperty(string Name, SkipValue Value);

/// <summary>One row of the skip table (§4.2).</summary>
internal sealed record SkipRow
{
    /// <summary>Unique; the coverage test reports rows by it.</summary>
    public required string Id { get; init; }

    /// <summary>The fact's <c>how</c>; null on a modifier row.</summary>
    public required SkipHow? How { get; init; }

    /// <summary>The syntax it matches.</summary>
    public required SkipKind Kind { get; init; }

    /// <summary>The test framework it applies to.</summary>
    public required string? Framework { get; init; }

    /// <summary>For <see cref="SkipKind.NamedArgument"/>: the attribute names; <c>test</c> for every test attribute of the framework.</summary>
    public required IReadOnlySet<string>? Attributes { get; init; }

    /// <summary>The attribute, named argument, <c>T.M</c> or thrown type.</summary>
    public required string Member { get; init; }

    /// <summary>Where an attribute or named argument is read.</summary>
    public required IReadOnlySet<SkipTarget> On { get; init; }

    /// <summary>Whether it skips only some cases (§8.2).</summary>
    public required bool Cases { get; init; }

    /// <summary>Whether every match is conditional.</summary>
    public required bool Conditional { get; init; }

    /// <summary>The parameters, in declaration order; null when the row has none.</summary>
    public required IReadOnlyList<SkipParameter>? Parameters { get; init; }

    /// <summary>The named properties an attribute row reads.</summary>
    public required IReadOnlyList<SkipProperty> Properties { get; init; }

    /// <summary>For <see cref="SkipKind.NamedArgument"/>: what the argument means.</summary>
    public required SkipValue? Value { get; init; }

    /// <summary>The folded reasons that mean "not skipped".</summary>
    public required NoneValues None { get; init; }

    /// <summary>Whether the row has a <c>none</c> field (validation only).</summary>
    public required bool HasNone { get; init; }

    /// <summary>On a modifier row: the members of the rows it modifies.</summary>
    public required IReadOnlySet<string>? Modifies { get; init; }

    /// <summary>On a call or throw row: the exception type names a catch can catch the skip by (§7).</summary>
    public required IReadOnlySet<string>? Throws { get; init; }

    /// <summary>Whether it modifies other rows' skips rather than giving one.</summary>
    public bool IsModifier => How is null;

    /// <summary>The parameters; empty when none.</summary>
    public IReadOnlyList<SkipParameter> ParameterList => Parameters ?? [];

    /// <summary>Every value the row's own field, parameters and properties have.</summary>
    public IEnumerable<SkipValue> Values =>
        (Value is { } own ? [own] : Array.Empty<SkipValue>())
            .Concat(ParameterList.Select(p => p.Value))
            .Concat(Properties.Select(p => p.Value));

    /// <summary>The fewest arguments that bind.</summary>
    public int MinArguments => ParameterList.Count(p => !p.Optional && !p.IsParams);

    /// <summary>The most arguments that bind; <see cref="int.MaxValue"/> with a <c>params</c> parameter.</summary>
    public int MaxArguments => ParameterList.Any(p => p.IsParams) ? int.MaxValue : ParameterList.Count;

    /// <summary>The parameter a positional argument at this position binds to, or null.</summary>
    /// <param name="position">The 0-based position.</param>
    /// <returns>The parameter.</returns>
    public SkipParameter? At(int position) =>
        position < ParameterList.Count ? ParameterList[position]
        : ParameterList.Count > 0 && ParameterList[^1].IsParams ? ParameterList[^1]
        : null;
}
