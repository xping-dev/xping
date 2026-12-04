// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Text.Json;

namespace Xping.Analyzers.CSharp.Timeouts;

/// <summary>
/// The timeout pattern table (Spec 014 §4), read from the embedded <c>Timeouts/timeouts.json</c>
/// and validated (§4.4). A broken table is a bug, so it throws rather than reporting.
/// </summary>
internal sealed class TimeoutPatterns
{
    private static readonly Lazy<TimeoutPatterns> Embedded = new(LoadEmbedded);

    private static readonly HashSet<string> RowFields = new(StringComparer.Ordinal)
    {
        "id", "source", "kind", "excludeReceivers", "framework", "member", "on", "params", "infinite", "unresolvedAt",
    };

    private static readonly HashSet<string> ParamFields = new(StringComparer.Ordinal) { "names", "role", "optional", "ifUnknown" };

    private readonly Dictionary<(PatternKind Kind, string Member), List<TimeoutRow>> _byMember;

    private TimeoutPatterns(IReadOnlyList<TimeoutRow> rows)
    {
        Rows = rows;
        _byMember = [];
        foreach (TimeoutRow row in rows)
        {
            if (!_byMember.TryGetValue((row.Kind, row.Member), out List<TimeoutRow>? list))
                _byMember[(row.Kind, row.Member)] = list = [];
            list.Add(row);
        }
    }

    /// <summary>The embedded table.</summary>
    public static TimeoutPatterns Default => Embedded.Value;

    /// <summary>Every row, in table order.</summary>
    public IReadOnlyList<TimeoutRow> Rows { get; }

    /// <summary>The rows of one kind and member, in table order.</summary>
    /// <param name="kind">The kind.</param>
    /// <param name="member">The member (§4.2).</param>
    /// <returns>The rows; empty when none.</returns>
    public IReadOnlyList<TimeoutRow> Of(PatternKind kind, string member) =>
        _byMember.TryGetValue((kind, member), out List<TimeoutRow>? rows) ? rows : [];

    /// <summary>The rows of one kind, in table order.</summary>
    /// <param name="kind">The kind.</param>
    /// <returns>The rows.</returns>
    public IEnumerable<TimeoutRow> Of(PatternKind kind) => Rows.Where(r => r.Kind == kind);

    /// <summary>Parses and validates a table (§4.4).</summary>
    /// <param name="json">The table's JSON.</param>
    /// <returns>The table.</returns>
    /// <exception cref="InvalidDataException">The table breaks a rule of §4.4.</exception>
    public static TimeoutPatterns Parse(string json)
    {
        ArgumentNullException.ThrowIfNull(json);
        try
        {
            using JsonDocument document = JsonDocument.Parse(json);
            if (document.RootElement.ValueKind != JsonValueKind.Object
                || !document.RootElement.TryGetProperty("rows", out JsonElement rowsElement)
                || rowsElement.ValueKind != JsonValueKind.Array)
            {
                throw Invalid("the table has no \"rows\" array");
            }

            foreach (JsonProperty property in document.RootElement.EnumerateObject())
            {
                if (property.Name != "rows")
                    throw Invalid($"unknown field \"{property.Name}\"");
            }

            List<TimeoutRow> rows = [.. rowsElement.EnumerateArray().Select(Row)];
            Validate(rows);
            return new TimeoutPatterns(rows);
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException or KeyNotFoundException)
        {
            throw new InvalidDataException("The timeout table is not valid: " + e.Message, e);
        }
    }

    private static TimeoutPatterns LoadEmbedded()
    {
        const string name = "Xping.Analyzers.CSharp.Timeouts.timeouts.json";
        using Stream stream = typeof(TimeoutPatterns).Assembly.GetManifestResourceStream(name)
            ?? throw new InvalidOperationException($"{name} is not embedded.");
        using StreamReader reader = new(stream);
        return Parse(reader.ReadToEnd());
    }

    private static TimeoutRow Row(JsonElement row)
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
        PatternKind kind = kindText switch
        {
            "testAttributeArgument" => PatternKind.TestAttributeArgument,
            "attribute" => PatternKind.Attribute,
            "creation" => PatternKind.Creation,
            "instanceCall" => PatternKind.InstanceCall,
            "staticCall" => PatternKind.StaticCall,
            _ => throw Invalid($"{id}: unknown kind \"{kindText}\""),
        };

        HashSet<AttributeTarget> on = [];
        if (row.TryGetProperty("on", out JsonElement onElement))
        {
            foreach (string target in Strings(onElement))
            {
                on.Add(target switch
                {
                    "method" => AttributeTarget.Method,
                    "class" => AttributeTarget.Class,
                    _ => throw Invalid($"{id}: unknown \"on\" value \"{target}\""),
                });
            }
        }
        else
        {
            on.Add(AttributeTarget.Method);
        }

        List<PatternParameter> parameters = [];
        if (row.TryGetProperty("params", out JsonElement paramsElement))
        {
            foreach (JsonElement parameter in paramsElement.EnumerateArray())
                parameters.Add(Parameter(id, parameter));
        }

        return new TimeoutRow
        {
            Id = id,
            Source = Required(row, "source"),
            Kind = kind,
            ExcludeReceivers = row.TryGetProperty("excludeReceivers", out JsonElement excluded)
                ? new HashSet<string>(Strings(excluded), StringComparer.Ordinal)
                : new HashSet<string>(StringComparer.Ordinal),
            Framework = row.TryGetProperty("framework", out JsonElement framework) ? framework.GetString() : null,
            Member = Required(row, "member"),
            On = on,
            Parameters = parameters,
            Infinite = Values(id, row, "infinite"),
            UnresolvedAt = Values(id, row, "unresolvedAt"),
        };
    }

    private static PatternParameter Parameter(string id, JsonElement parameter)
    {
        if (parameter.ValueKind != JsonValueKind.Object)
            throw Invalid($"{id}: a parameter is not an object");
        foreach (JsonProperty property in parameter.EnumerateObject())
        {
            if (!ParamFields.Contains(property.Name))
                throw Invalid($"{id}: unknown parameter field \"{property.Name}\"");
        }

        string role = Required(parameter, "role");
        string ifUnknown = parameter.TryGetProperty("ifUnknown", out JsonElement unknown) ? unknown.GetString()! : "unresolved";
        List<string> names = [.. Strings(parameter.GetProperty("names"))];
        if (names.Count == 0)
            throw Invalid($"{id}: a parameter has no names");

        return new PatternParameter(
            names,
            role switch
            {
                "limit" => true,
                "ignored" => false,
                _ => throw Invalid($"{id}: unknown role \"{role}\""),
            },
            parameter.TryGetProperty("optional", out JsonElement optional) && optional.GetBoolean(),
            ifUnknown switch
            {
                "unresolved" => IfUnknown.Unresolved,
                "token" => IfUnknown.Token,
                "skip" => IfUnknown.Skip,
                _ => throw Invalid($"{id}: unknown ifUnknown \"{ifUnknown}\""),
            });
    }

    // A single value or a list of them.
    private static LimitValues Values(string id, JsonElement row, string field)
    {
        if (!row.TryGetProperty(field, out JsonElement element))
            return LimitValues.None;

        LimitValues values = LimitValues.None;
        IEnumerable<string> texts = element.ValueKind == JsonValueKind.Array ? Strings(element) : [element.GetString()!];
        foreach (string text in texts)
        {
            values |= text switch
            {
                "minusOne" => LimitValues.MinusOne,
                "nonPositive" => LimitValues.NonPositive,
                "maxInt" => LimitValues.MaxInt,
                _ => throw Invalid($"{id}: unknown {field} value \"{text}\""),
            };
        }

        return values;
    }

    private static void Validate(List<TimeoutRow> rows)
    {
        HashSet<string> ids = new(StringComparer.Ordinal);
        foreach (TimeoutRow row in rows)
        {
            if (!ids.Add(row.Id))
                throw Invalid($"two rows share the id \"{row.Id}\"");

            int limits = row.Parameters.Count(p => p.IsLimit);
            if (row.Kind == PatternKind.TestAttributeArgument)
            {
                // Its member is the argument: it has no parameters to bind.
                if (row.Parameters.Count > 0)
                    throw Invalid($"{row.Id}: a testAttributeArgument row has no params");
            }
            else if (limits != 1)
            {
                throw Invalid($"{row.Id}: a row has exactly one limit parameter, not {limits}");
            }

            if (row.Kind is PatternKind.Attribute or PatternKind.TestAttributeArgument && row.Framework is null)
                throw Invalid($"{row.Id}: an attribute row names its framework");
        }

        for (int i = 0; i < rows.Count; i++)
        {
            for (int j = i + 1; j < rows.Count; j++)
            {
                TimeoutRow a = rows[i];
                TimeoutRow b = rows[j];
                if (a.Kind == b.Kind
                    && string.Equals(a.Member, b.Member, StringComparison.Ordinal)
                    && string.Equals(a.Framework, b.Framework, StringComparison.Ordinal)
                    && a.MinArguments <= b.MaxArguments
                    && b.MinArguments <= a.MaxArguments)
                {
                    throw Invalid($"{a.Id} and {b.Id} can bind the same argument count");
                }
            }
        }
    }

    private static string Required(JsonElement element, string name) =>
        element.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.String && value.GetString() is { Length: > 0 } text
            ? text
            : throw Invalid($"a row or parameter has no \"{name}\"");

    private static IEnumerable<string> Strings(JsonElement array) =>
        array.EnumerateArray().Select(e => e.GetString() ?? throw Invalid("a list holds a non-string"));

    private static InvalidDataException Invalid(string message) => new("The timeout table is not valid: " + message);
}

/// <summary>A row's <c>kind</c> (§4.2).</summary>
internal enum PatternKind
{
    /// <summary>A named argument on the attribute that made the method a test.</summary>
    TestAttributeArgument,

    /// <summary>An attribute of its own.</summary>
    Attribute,

    /// <summary><c>new T(…)</c>, and target-typed <c>new(…)</c> where the declared type is written as <c>T</c>.</summary>
    Creation,

    /// <summary><c>&lt;any receiver&gt;.M(…)</c>.</summary>
    InstanceCall,

    /// <summary><c>T.M(…)</c>, <c>T</c> by type name.</summary>
    StaticCall,
}

/// <summary>Where an <c>attribute</c> row is read (§6.2).</summary>
internal enum AttributeTarget
{
    /// <summary>On the test method.</summary>
    Method,

    /// <summary>On the class that declares the test.</summary>
    Class,
}

/// <summary>What a <c>limit</c> argument that folds to unresolved means (§7.3).</summary>
internal enum IfUnknown
{
    /// <summary>The fact is unresolved.</summary>
    Unresolved,

    /// <summary>A token-like argument gives no fact; anything else an unresolved one.</summary>
    Token,

    /// <summary>No fact: the argument may be a task.</summary>
    Skip,
}

/// <summary>Folded values a row's <c>infinite</c> or <c>unresolvedAt</c> names (§4.2).</summary>
[Flags]
internal enum LimitValues
{
    /// <summary>None.</summary>
    None = 0,

    /// <summary>The BCL's <c>-1</c> ms.</summary>
    MinusOne = 1,

    /// <summary>Zero or less.</summary>
    NonPositive = 2,

    /// <summary><c>2147483647</c>, MSTest's <c>TestTimeout.Infinite</c>.</summary>
    MaxInt = 4,
}

/// <summary>One parameter of a row.</summary>
/// <param name="Names">Every name the overloads give this position.</param>
/// <param name="IsLimit">Whether it holds the limit (role <c>limit</c>) or is ignored.</param>
/// <param name="Optional">Whether it may be left out.</param>
/// <param name="IfUnknown">What an unfoldable limit means (§7.3).</param>
internal sealed record PatternParameter(IReadOnlyList<string> Names, bool IsLimit, bool Optional, IfUnknown IfUnknown);

/// <summary>One row of the timeout table (§4.2).</summary>
internal sealed record TimeoutRow
{
    /// <summary>Unique; the coverage test reports rows by it.</summary>
    public required string Id { get; init; }

    /// <summary>The fact's <c>source</c>.</summary>
    public required string Source { get; init; }

    /// <summary>The syntax it matches.</summary>
    public required PatternKind Kind { get; init; }

    /// <summary>For <see cref="PatternKind.InstanceCall"/>: receivers, by last identifier, that don't match.</summary>
    public required IReadOnlySet<string> ExcludeReceivers { get; init; }

    /// <summary>The test framework it applies to; null for every one.</summary>
    public required string? Framework { get; init; }

    /// <summary>The attribute, type, method, <c>T.M</c> or named argument.</summary>
    public required string Member { get; init; }

    /// <summary>For <see cref="PatternKind.Attribute"/>: where it is read.</summary>
    public required IReadOnlySet<AttributeTarget> On { get; init; }

    /// <summary>The parameters, in declaration order.</summary>
    public required IReadOnlyList<PatternParameter> Parameters { get; init; }

    /// <summary>The values that mean "no limit".</summary>
    public required LimitValues Infinite { get; init; }

    /// <summary>The values the API doesn't treat as a limit of its own.</summary>
    public required LimitValues UnresolvedAt { get; init; }

    /// <summary>The fewest arguments that bind.</summary>
    public int MinArguments => Parameters.Count(p => !p.Optional);

    /// <summary>The most arguments that bind.</summary>
    public int MaxArguments => Parameters.Count;
}
