// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Globalization;
using System.Text.Json.Nodes;

namespace Xping.Cli.IntegrationTests;

/// <summary>How a schema change affects files of an earlier version (Spec 007 §10).</summary>
internal enum ChangeKind
{
    /// <summary>Text for people only: no bump needed.</summary>
    Neutral,

    /// <summary>Allowed within a major with a minor bump.</summary>
    Additive,

    /// <summary>Only in a new major, in a new file.</summary>
    Breaking,
}

/// <summary>One change between a baseline schema and the current one.</summary>
/// <param name="Kind">Its kind.</param>
/// <param name="Pointer">Where, as a JSON pointer into the schema.</param>
/// <param name="What">What changed, for the failure message.</param>
internal sealed record SchemaChange(ChangeKind Kind, string Pointer, string What)
{
    public override string ToString() => $"{Kind} at {Pointer}: {What}";
}

/// <summary>
/// Compares a schema with its frozen baseline (Spec 007 §10). Walks both trees in parallel through
/// <c>properties</c>, <c>items</c>, <c>prefixItems</c>, <c>$defs</c>, <c>additionalProperties</c>
/// and <c>allOf</c>/<c>anyOf</c>/<c>oneOf</c> by index, and classifies every difference.
/// </summary>
internal static class SchemaCompatibility
{
    public const string VersionKeyword = "x-xping-version";

    private static readonly HashSet<string> NeutralKeywords =
        new(["description", "title", "examples", "$comment", "default"], StringComparer.Ordinal);

    // Raising one of these (or removing it) lets through what passed before.
    private static readonly HashSet<string> UpperBounds =
        new(["maxLength", "maxItems", "maximum", "exclusiveMaximum", "maxProperties"], StringComparer.Ordinal);

    // Lowering one of these (or removing it) lets through what passed before.
    private static readonly HashSet<string> LowerBounds =
        new(["minLength", "minItems", "minimum", "exclusiveMinimum", "minProperties"], StringComparer.Ordinal);

    /// <summary>
    /// What is wrong with going from <paramref name="baseline"/> to <paramref name="current"/>:
    /// every breaking change, and an additive change without a minor bump. Empty when compatible.
    /// </summary>
    public static IReadOnlyList<string> Problems(JsonNode baseline, JsonNode current)
    {
        var problems = new List<string>();
        (int Major, int Minor)? before = Version(baseline);
        (int Major, int Minor)? after = Version(current);
        if (before is null || after is null)
        {
            problems.Add($"Both schemas need a top-level \"{VersionKeyword}\": \"major.minor\".");
            return problems;
        }

        if (after.Value.Major != before.Value.Major)
            problems.Add($"The major changed ({Show(before.Value)} → {Show(after.Value)}): a new major is a new file.");
        else if (after.Value.Minor < before.Value.Minor)
            problems.Add($"The version went down ({Show(before.Value)} → {Show(after.Value)}).");

        IReadOnlyList<SchemaChange> changes = Compare(baseline, current);
        problems.AddRange(changes.Where(c => c.Kind == ChangeKind.Breaking).Select(c => c.ToString()));

        bool bumped = after.Value.Major == before.Value.Major && after.Value.Minor > before.Value.Minor;
        if (!bumped && changes.Any(c => c.Kind == ChangeKind.Additive))
        {
            problems.Add(
                $"An additive change needs a minor bump of \"{VersionKeyword}\" (still {Show(after.Value)}): "
                + string.Join("; ", changes.Where(c => c.Kind == ChangeKind.Additive)));
        }

        return problems;
    }

    /// <summary>Every change between the two schemas, the version keyword aside.</summary>
    public static IReadOnlyList<SchemaChange> Compare(JsonNode baseline, JsonNode current)
    {
        var changes = new List<SchemaChange>();
        string? newVersion = (current as JsonObject)?[VersionKeyword] is JsonValue v && v.TryGetValue(out string? text) ? text : null;
        Walk(baseline, current, "#", changes, newVersion);
        return changes;
    }

    public static (int Major, int Minor)? Version(JsonNode schema)
    {
        if (schema is not JsonObject obj || obj[VersionKeyword] is not JsonValue value || !value.TryGetValue(out string? text))
            return null;
        string[] parts = text.Split('.');
        if (parts.Length != 2
            || !int.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out int major)
            || !int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out int minor))
        {
            return null;
        }

        return (major, minor);
    }

    private static string Show((int Major, int Minor) version) =>
        $"{version.Major.ToString(CultureInfo.InvariantCulture)}.{version.Minor.ToString(CultureInfo.InvariantCulture)}";

    private static void Walk(JsonNode? before, JsonNode? after, string pointer, List<SchemaChange> changes, string? newVersion)
    {
        if (before is not JsonObject old || after is not JsonObject now)
        {
            // A boolean schema (or a non-schema value): only equality is understood.
            if (!JsonNode.DeepEquals(before, after))
                changes.Add(new(ChangeKind.Breaking, pointer, "the schema changed"));
            return;
        }

        foreach (string keyword in old.Select(p => p.Key).Union(now.Select(p => p.Key)).Order(StringComparer.Ordinal))
        {
            JsonNode? was = old[keyword];
            JsonNode? @is = now[keyword];
            bool inOld = old.ContainsKey(keyword);
            bool inNew = now.ContainsKey(keyword);
            string at = $"{pointer}/{keyword}";

            if (NeutralKeywords.Contains(keyword) || (pointer == "#" && keyword == VersionKeyword))
                continue;

            switch (keyword)
            {
                case "properties":
                    Members(was, @is, at, changes, newVersion, (name, added) =>
                    {
                        bool required = now["required"] is JsonArray list && list.Any(r => (string?)r == name);
                        return added && !required ? ChangeKind.Additive : ChangeKind.Breaking;
                    });
                    break;
                case "$defs":
                    Members(was, @is, at, changes, newVersion, (_, added) => added ? ChangeKind.Additive : ChangeKind.Breaking);
                    break;
                case "required":
                    SetChange(was, @is, at, changes, added: ChangeKind.Breaking, removed: ChangeKind.Breaking, "required");
                    break;
                case "enum":
                    SetChange(was, @is, at, changes, added: ChangeKind.Additive, removed: ChangeKind.Breaking, "enum value");
                    break;
                case "items" or "additionalProperties":
                    if (was is JsonObject && @is is JsonObject)
                        Walk(was, @is, at, changes, newVersion);
                    else if (!JsonNode.DeepEquals(was, @is))
                        changes.Add(new(ChangeKind.Breaking, at, $"{Show(was, inOld)} → {Show(@is, inNew)}"));
                    break;
                case "prefixItems" or "allOf":
                    Branches(was, @is, at, changes, newVersion, ChangeKind.Breaking);
                    break;
                case "anyOf" or "oneOf":
                    Branches(was, @is, at, changes, newVersion, ChangeKind.Additive);
                    break;
                case "x-xping-sensitive":
                    if (!JsonNode.DeepEquals(was, @is))
                        changes.Add(new(inNew && IsTrue(@is) ? ChangeKind.Additive : ChangeKind.Breaking, at, $"{Show(was, inOld)} → {Show(@is, inNew)}"));
                    break;
                case "const" when pointer == "#/properties/schemaVersion":
                    // The schemaVersion const follows the version keyword; that is a bump, not a break.
                    if (!JsonNode.DeepEquals(was, @is) && !(@is is JsonValue c && c.TryGetValue(out string? text) && text == newVersion))
                        changes.Add(new(ChangeKind.Breaking, at, $"{Show(was, inOld)} → {Show(@is, inNew)}"));
                    break;
                default:
                    // Anything else (type, pattern, format, $ref, and subschemas the walk doesn't
                    // enter, such as if/then/not, where an addition can tighten) breaks on any
                    // change but a neutral one.
                    if (UpperBounds.Contains(keyword) || LowerBounds.Contains(keyword))
                        Bound(keyword, was, @is, inOld, inNew, at, changes);
                    else if (inOld != inNew || !JsonNode.DeepEquals(WithoutNeutral(was), WithoutNeutral(@is)))
                        changes.Add(new(ChangeKind.Breaking, at, $"{Show(was, inOld)} → {Show(@is, inNew)}"));
                    break;
            }
        }
    }

    private static void Members(
        JsonNode? before,
        JsonNode? after,
        string pointer,
        List<SchemaChange> changes,
        string? newVersion,
        Func<string, bool, ChangeKind> kindOf)
    {
        var old = before as JsonObject ?? [];
        var now = after as JsonObject ?? [];
        foreach (string name in old.Select(p => p.Key).Union(now.Select(p => p.Key)).Order(StringComparer.Ordinal))
        {
            string at = $"{pointer}/{name}";
            if (!now.ContainsKey(name))
                changes.Add(new(kindOf(name, false), at, "removed"));
            else if (!old.ContainsKey(name))
                changes.Add(new(kindOf(name, true), at, "added"));
            else
                Walk(old[name], now[name], at, changes, newVersion);
        }
    }

    private static void Branches(
        JsonNode? before, JsonNode? after, string pointer, List<SchemaChange> changes, string? newVersion, ChangeKind addedKind)
    {
        var old = before as JsonArray ?? [];
        var now = after as JsonArray ?? [];
        for (int i = 0; i < Math.Max(old.Count, now.Count); i++)
        {
            string at = $"{pointer}/{i.ToString(CultureInfo.InvariantCulture)}";
            if (i >= now.Count)
                changes.Add(new(ChangeKind.Breaking, at, "removed"));
            else if (i >= old.Count)
                changes.Add(new(addedKind, at, "added"));
            else
                Walk(old[i], now[i], at, changes, newVersion);
        }
    }

    private static void SetChange(
        JsonNode? before, JsonNode? after, string pointer, List<SchemaChange> changes, ChangeKind added, ChangeKind removed, string what)
    {
        string[] old = Values(before);
        string[] now = Values(after);
        foreach (string value in now.Except(old, StringComparer.Ordinal))
            changes.Add(new(added, pointer, $"{what} {value} added"));
        foreach (string value in old.Except(now, StringComparer.Ordinal))
            changes.Add(new(removed, pointer, $"{what} {value} removed"));
    }

    private static string[] Values(JsonNode? node) =>
        node is JsonArray array ? [.. array.Select(v => v?.ToJsonString() ?? "null")] : [];

    private static void Bound(
        string keyword, JsonNode? before, JsonNode? after, bool inOld, bool inNew, string pointer, List<SchemaChange> changes)
    {
        if (JsonNode.DeepEquals(before, after))
            return;

        bool upper = UpperBounds.Contains(keyword);
        bool looser;
        if (!inNew)
            looser = true;
        else if (!inOld)
            looser = false;
        else
            looser = upper ? Number(after) > Number(before) : Number(after) < Number(before);

        changes.Add(new(looser ? ChangeKind.Additive : ChangeKind.Breaking, pointer, $"{Show(before, inOld)} → {Show(after, inNew)}"));
    }

    private static JsonNode? WithoutNeutral(JsonNode? node)
    {
        switch (node)
        {
            case JsonObject obj:
                var copy = new JsonObject();
                foreach (KeyValuePair<string, JsonNode?> property in obj)
                {
                    if (!NeutralKeywords.Contains(property.Key))
                        copy[property.Key] = WithoutNeutral(property.Value);
                }

                return copy;
            case JsonArray array:
                return new JsonArray([.. array.Select(WithoutNeutral)]);
            default:
                return node?.DeepClone();
        }
    }

    // Through the JSON text: a value built in code holds an int, which TryGetValue<double> refuses.
    private static double Number(JsonNode? node) =>
        node is JsonValue && double.TryParse(node.ToJsonString(), NumberStyles.Float, CultureInfo.InvariantCulture, out double number)
            ? number
            : double.NaN;

    private static bool IsTrue(JsonNode? node) => node is JsonValue value && value.TryGetValue(out bool flag) && flag;

    private static string Show(JsonNode? node, bool present) => present ? node?.ToJsonString() ?? "null" : "(absent)";
}
