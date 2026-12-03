// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Text.Json;
using Xping.Core.Facts;

namespace Xping.Analyzers.CSharp.Assertions;

/// <summary>
/// The embedded assertion tables (Spec 013 §5): one JSON file per library under
/// <c>Assertions/</c>, loaded once and validated (§5.5). A table that fails validation is a bug in
/// this build, never a user error.
/// </summary>
internal static class AssertionTables
{
    private const string ResourcePrefix = "Xping.Analyzers.CSharp.Assertions.";

    private static readonly HashSet<string> LibraryFields = new(StringComparer.Ordinal)
    {
        "library", "versions", "when", "entryPoints", "exceptions", "rows", "constraints", "times",
    };

    private static readonly HashSet<string> RowFields = new(StringComparer.Ordinal)
    {
        "member", "qualifier", "typeArgs", "params", "aspect", "level", "expected", "lambdaCalls", "kind", "perElement",
    };

    private static readonly HashSet<string> ParameterFields = new(StringComparer.Ordinal)
    {
        "name", "role", "accepts", "optional", "params", "strict",
    };

    private static readonly HashSet<string> WhenFields = new(StringComparer.Ordinal) { "framework", "always", "using" };

    private static readonly HashSet<string> EntryPointKinds = new(StringComparer.Ordinal) { "static", "chain", "prefix", "verification" };

    private static readonly Lazy<IReadOnlyList<AssertionTable>> Embedded = new(LoadEmbedded);

    /// <summary>Every embedded table, ordered by library.</summary>
    public static IReadOnlyList<AssertionTable> All => Embedded.Value;

    /// <summary>The names of the embedded table files, ordinal.</summary>
    /// <returns>The resource names without the prefix (<c>xunit.json</c>).</returns>
    public static IReadOnlyList<string> ResourceNames() =>
    [
        .. typeof(AssertionTables).Assembly.GetManifestResourceNames()
            .Where(n => n.StartsWith(ResourcePrefix, StringComparison.Ordinal) && n.EndsWith(".json", StringComparison.Ordinal))
            .Select(n => n[ResourcePrefix.Length..])
            .Order(StringComparer.Ordinal),
    ];

    /// <summary>Reads one table's JSON and validates it on its own (§5.5).</summary>
    /// <param name="json">The table file's text.</param>
    /// <returns>The table.</returns>
    /// <exception cref="InvalidDataException">The table breaks a rule of §5.5.</exception>
    public static AssertionTable Parse(string json)
    {
        ArgumentNullException.ThrowIfNull(json);

        using JsonDocument document = ParseJson(json);
        JsonElement root = document.RootElement;
        if (root.ValueKind != JsonValueKind.Object)
            throw Invalid("(unknown)", "the table is not a JSON object");

        string library = RequiredString(root, "library", "(unknown)");
        CheckFields(root, LibraryFields, library, "the table");

        // §5.2: the major versions the rows cover, as an array of digit strings (["2", "3"]).
        foreach (JsonElement version in OptionalArray(root, "versions", library))
        {
            string major = StringValue(version, library, "a version");
            if (!major.All(char.IsAsciiDigit))
                throw Invalid(library, $"version '{major}' is not a major version number");
        }

        TableWhen when = When(root, library);
        HashSet<string> statics = new(StringComparer.Ordinal);
        foreach (JsonElement entry in Array(root, "entryPoints", library))
        {
            if (entry.ValueKind != JsonValueKind.Object)
                throw Invalid(library, "an entry point is not an object");
            foreach (JsonProperty property in entry.EnumerateObject())
            {
                if (!EntryPointKinds.Contains(property.Name))
                    throw Invalid(library, $"unknown entry point kind '{property.Name}'");
                string name = property.Value.ValueKind == JsonValueKind.String ? property.Value.GetString()! : throw Invalid(library, $"entry point '{property.Name}' is not a string");

                // TODO(spec): Spec 013 §20 phases 3–4 — chain, prefix and verification entry points.
                if (string.Equals(property.Name, "static", StringComparison.Ordinal))
                    statics.Add(name);
            }
        }

        HashSet<string> exceptions = new(
            OptionalArray(root, "exceptions", library).Select(e => StringValue(e, library, "exceptions")),
            StringComparer.Ordinal);

        List<AssertionRow> rows = [.. Array(root, "rows", library).Select(r => Row(r, library))];

        // TODO(spec): Spec 013 §20 phases 2 and 4 — read the constraints and times sub-tables.
        foreach (JsonElement row in OptionalArray(root, "constraints", library).Concat(OptionalArray(root, "times", library)))
            Row(row, library);

        Validate(library, rows);

        return new AssertionTable
        {
            Library = library,
            When = when,
            StaticEntryPoints = statics,
            Exceptions = exceptions,
            Rows = rows,
            ByMember = rows
                .GroupBy(r => r.Member, StringComparer.Ordinal)
                .ToDictionary(g => g.Key, g => (IReadOnlyList<AssertionRow>)[.. g], StringComparer.Ordinal),
        };
    }

    /// <summary>Checks rules that span tables: matcher IDs are unique across all of them (§5.4).</summary>
    /// <param name="tables">The tables.</param>
    /// <exception cref="InvalidDataException">Two rows share an ID.</exception>
    public static void ValidateAcross(IEnumerable<AssertionTable> tables)
    {
        ArgumentNullException.ThrowIfNull(tables);

        HashSet<string> libraries = new(StringComparer.Ordinal);
        HashSet<string> ids = new(StringComparer.Ordinal);
        foreach (AssertionTable table in tables)
        {
            if (!libraries.Add(table.Library))
                throw Invalid(table.Library, "two tables have this library");
            foreach (AssertionRow row in table.Rows)
            {
                if (!ids.Add(row.MatcherId))
                    throw Invalid(table.Library, $"matcher ID '{row.MatcherId}' is used twice");
            }
        }
    }

    private static List<AssertionTable> LoadEmbedded()
    {
        List<AssertionTable> tables = [];
        foreach (string name in ResourceNames())
        {
            using Stream stream = typeof(AssertionTables).Assembly.GetManifestResourceStream(ResourcePrefix + name)
                ?? throw new InvalidOperationException($"{name} is not embedded.");
            using StreamReader reader = new(stream);
            tables.Add(Parse(reader.ReadToEnd()));
        }

        tables.Sort((a, b) => string.CompareOrdinal(a.Library, b.Library));
        ValidateAcross(tables);
        return tables;
    }

    private static JsonDocument ParseJson(string json)
    {
        try
        {
            return JsonDocument.Parse(json);
        }
        catch (JsonException e)
        {
            throw new InvalidDataException("An assertion table is not valid JSON: " + e.Message, e);
        }
    }

    private static TableWhen When(JsonElement root, string library)
    {
        if (!root.TryGetProperty("when", out JsonElement when) || when.ValueKind != JsonValueKind.Object)
            throw Invalid(library, "'when' is missing or not an object");
        CheckFields(when, WhenFields, library, "'when'");

        string? framework = when.TryGetProperty("framework", out JsonElement f) ? StringValue(f, library, "when.framework") : null;
        bool always = when.TryGetProperty("always", out JsonElement a) && Bool(a, library, "when.always");
        string? @using = when.TryGetProperty("using", out JsonElement u) ? StringValue(u, library, "when.using") : null;
        if ((framework is null ? 0 : 1) + (always ? 1 : 0) + (@using is null ? 0 : 1) != 1)
            throw Invalid(library, "'when' must set exactly one of framework, always, using");

        return new TableWhen(framework, always, @using);
    }

    private static AssertionRow Row(JsonElement row, string library)
    {
        if (row.ValueKind != JsonValueKind.Object)
            throw Invalid(library, "a row is not an object");
        string member = RequiredString(row, "member", library);
        CheckFields(row, RowFields, library, $"row '{member}'");

        string? qualifier = row.TryGetProperty("qualifier", out JsonElement q) ? StringValue(q, library, member + ".qualifier") : null;
        string where = qualifier is null ? member : $"{member}({qualifier})";

        List<RowParameter> parameters = [.. Array(row, "params", library).Select(p => Parameter(p, library, where))];

        return new AssertionRow
        {
            Library = library,
            Member = member,
            Qualifier = qualifier,
            TypeArgs = Enum<RowTypeArgs>(row, "typeArgs", library, where) ?? RowTypeArgs.None,
            Parameters = parameters,
            Aspect = Enum<SubjectAspect>(row, "aspect", library, where) ?? SubjectAspect.Value,
            Level = Enum<AssertionLevel>(row, "level", library, where),
            Expected = row.TryGetProperty("expected", out JsonElement e) ? StringValue(e, library, where + ".expected") : null,
            LambdaCalls = row.TryGetProperty("lambdaCalls", out JsonElement l)
                ? [.. ArrayValue(l, library, where + ".lambdaCalls").Select(c => StringValue(c, library, where + ".lambdaCalls"))]
                : null,
            Kind = Enum<RowKind>(row, "kind", library, where) ?? RowKind.Assertion,
            PerElement = row.TryGetProperty("perElement", out JsonElement pe) && Bool(pe, library, where + ".perElement"),
        };
    }

    private static RowParameter Parameter(JsonElement parameter, string library, string where)
    {
        if (parameter.ValueKind != JsonValueKind.Object)
            throw Invalid(library, $"a parameter of {where} is not an object");
        string name = RequiredString(parameter, "name", library);
        CheckFields(parameter, ParameterFields, library, $"parameter '{name}' of {where}");
        string at = $"{where}.{name}";

        HashSet<ArgumentClass> accepts = parameter.TryGetProperty("accepts", out JsonElement a)
            ? [.. ArrayValue(a, library, at + ".accepts").Select(c => EnumValue<ArgumentClass>(c, library, at + ".accepts"))]
            : [.. System.Enum.GetValues<ArgumentClass>()];

        return new RowParameter
        {
            Name = name,
            Role = Enum<ParameterRoleKind>(parameter, "role", library, at) ?? throw Invalid(library, $"{at} has no role"),
            Accepts = accepts,
            Optional = parameter.TryGetProperty("optional", out JsonElement o) && Bool(o, library, at + ".optional"),
            IsParams = parameter.TryGetProperty("params", out JsonElement p) && Bool(p, library, at + ".params"),
            Strict = parameter.TryGetProperty("strict", out JsonElement s) && Bool(s, library, at + ".strict"),
        };
    }

    // §5.5, one table at a time.
    private static void Validate(string library, List<AssertionRow> rows)
    {
        HashSet<string> ids = new(StringComparer.Ordinal);
        HashSet<string> baseRows = new(StringComparer.Ordinal);
        foreach (AssertionRow row in rows)
        {
            string id = row.MatcherId;
            if (!ids.Add(id))
                throw Invalid(library, $"two rows have matcher ID '{id}'");
            if (row.Qualifier is null && !baseRows.Add(row.Member))
                throw Invalid(library, $"more than one row of '{row.Member}' has no qualifier");

            bool levelFromParameter = row.Parameters.Any(p => p.Role is ParameterRoleKind.Condition or ParameterRoleKind.Constraint or ParameterRoleKind.Times);
            if (row.Kind == RowKind.Assertion && row.Level is null && !levelFromParameter)
                throw Invalid(library, $"{id} has no level and no condition, constraint or times parameter");
            if (row.Level is not null && levelFromParameter)
                throw Invalid(library, $"{id} has a level and a condition, constraint or times parameter");
            if (row.Level == AssertionLevel.Trivial)
                throw Invalid(library, $"{id} is trivial: that comes from the subject (§7.3)");

            int roots = row.Parameters.Count(p => p.Role is ParameterRoleKind.Subject or ParameterRoleKind.Condition or ParameterRoleKind.Throws or ParameterRoleKind.Calls);
            if (roots > 1)
                throw Invalid(library, $"{id} has more than one subject, condition, throws or calls parameter");

            if (row.Kind == RowKind.Container && !row.Parameters.Any(p => p.Role == ParameterRoleKind.Body))
                throw Invalid(library, $"{id} is a container with no body");
            if (row.Kind != RowKind.Container && row.PerElement)
                throw Invalid(library, $"{id} is per element but not a container");

            if (row.TypeArgs == RowTypeArgs.Expected && (row.Parameters.Any(p => p.Role == ParameterRoleKind.Expected) || row.Expected is not null))
                throw Invalid(library, $"{id} takes its expected value from a type argument and from a parameter");

            if (row.LambdaCalls is not null && !row.Parameters.Any(p => p.Accepts.Contains(ArgumentClass.Lambda)))
                throw Invalid(library, $"{id} has lambdaCalls but no parameter that takes a lambda");

            foreach (RowParameter parameter in row.Parameters)
            {
                if (parameter.Optional && parameter.Role != ParameterRoleKind.Ignored)
                    throw Invalid(library, $"{id}.{parameter.Name} is optional but not ignored");
                if (parameter.Strict && parameter.Role is not (ParameterRoleKind.LowerBound or ParameterRoleKind.UpperBound))
                    throw Invalid(library, $"{id}.{parameter.Name} is strict but not a bound");
                if (parameter.Accepts.Count == 0)
                    throw Invalid(library, $"{id}.{parameter.Name} accepts nothing");
            }

            if (row.Parameters.Select(p => p.Name).Distinct(StringComparer.Ordinal).Count() != row.Parameters.Count)
                throw Invalid(library, $"{id} has two parameters with one name");
        }
    }

    private static void CheckFields(JsonElement element, HashSet<string> known, string library, string where)
    {
        foreach (JsonProperty property in element.EnumerateObject())
        {
            if (!known.Contains(property.Name))
                throw Invalid(library, $"{where} has unknown field '{property.Name}'");
        }
    }

    private static T? Enum<T>(JsonElement element, string property, string library, string where)
        where T : struct, Enum =>
        element.TryGetProperty(property, out JsonElement value) ? EnumValue<T>(value, library, $"{where}.{property}") : null;

    private static T EnumValue<T>(JsonElement value, string library, string where)
        where T : struct, Enum
    {
        string text = StringValue(value, library, where);

        // The JSON form is camelCase (Spec 003's); the enum names are Pascal.
        if (text.Length > 0 && char.IsLower(text[0])
            && System.Enum.TryParse(char.ToUpperInvariant(text[0]) + text[1..], ignoreCase: false, out T parsed)
            && System.Enum.IsDefined(parsed))
        {
            return parsed;
        }

        throw Invalid(library, $"{where} has unknown value '{text}'");
    }

    private static string RequiredString(JsonElement element, string property, string library) =>
        element.TryGetProperty(property, out JsonElement value)
            ? StringValue(value, library, property)
            : throw Invalid(library, $"'{property}' is missing");

    private static string StringValue(JsonElement value, string library, string where) =>
        value.ValueKind == JsonValueKind.String && value.GetString() is { Length: > 0 } text
            ? text
            : throw Invalid(library, $"{where} is not a non-empty string");

    private static bool Bool(JsonElement value, string library, string where) =>
        value.ValueKind switch
        {
            JsonValueKind.True => true,
            JsonValueKind.False => false,
            _ => throw Invalid(library, $"{where} is not a boolean"),
        };

    private static List<JsonElement> Array(JsonElement element, string property, string library) =>
        element.TryGetProperty(property, out JsonElement value)
            ? ArrayValue(value, library, property)
            : throw Invalid(library, $"'{property}' is missing");

    private static List<JsonElement> OptionalArray(JsonElement element, string property, string library) =>
        element.TryGetProperty(property, out JsonElement value) ? ArrayValue(value, library, property) : [];

    private static List<JsonElement> ArrayValue(JsonElement value, string library, string where) =>
        value.ValueKind == JsonValueKind.Array
            ? value.EnumerateArray().ToList()
            : throw Invalid(library, $"{where} is not an array");

    private static InvalidDataException Invalid(string library, string message) =>
        new($"Assertion table '{library}': {message}.");
}
