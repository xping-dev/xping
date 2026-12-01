// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Json.Schema;

namespace Xping.Core.Config;

/// <summary>
/// Turns schema failures into Xping's own messages (Spec 005 §8), from the failing keyword and the
/// schema node at the location. JsonSchema.Net's text is never shown.
/// </summary>
internal static class ConfigMessages
{
    /// <summary>The message for an integer outside its range.</summary>
    /// <param name="pointer">Where the value is.</param>
    /// <param name="value">The value as written.</param>
    /// <returns>The message.</returns>
    internal static string OutOfRange(string pointer, string value)
    {
        IReadOnlyList<string> path = ConfigPaths.Segments(pointer);
        JsonObject? node = ConfigSchema.NodeAt(path);
        return $"{ConfigPaths.Display(path)} is {value}; use a number from {node?["minimum"]} to {node?["maximum"]}";
    }

    /// <summary>The message for an unknown key, with a suggestion when exactly one sibling is close.</summary>
    /// <param name="parent">The mapping's path.</param>
    /// <param name="key">The unknown key.</param>
    /// <returns>The message.</returns>
    internal static string UnknownKey(IReadOnlyList<string> parent, string key)
    {
        string where = parent.Count == 0 ? "at the root" : "in " + ConfigPaths.Display(parent);
        IReadOnlyList<string> known = ConfigSchema.KnownKeys(ConfigSchema.NodeAt(parent)) ?? [];
        string[] close = [.. known.Where(k => EditDistance(k, key) <= 2)];
        return close.Length == 1
            ? $"unknown key '{key}' {where}; did you mean '{close[0]}'?"
            : $"unknown key '{key}' {where}";
    }

    /// <summary>The problems in a failed evaluation.</summary>
    /// <param name="results">The evaluation, in list format.</param>
    /// <param name="tree">The converted file.</param>
    /// <returns>One problem per failure, at most one per location.</returns>
    internal static IEnumerable<ConfigProblem> FromEvaluation(EvaluationResults results, YamlTree tree)
    {
        var failures = new List<(string Pointer, string Keyword, bool OnName)>();
        foreach (EvaluationResults detail in results.Details ?? [])
        {
            if (detail.Errors is not { Count: > 0 })
                continue;
            IReadOnlyList<string> schemaPath = ConfigPaths.Segments(detail.EvaluationPath.ToString());

            // A failed oneOf or anyOf branch is not an error by itself, and the combinator's own
            // failure isn't reported in a usable shape; ConfigValidator checks those rules itself.
            if (schemaPath.Any(s => s is "oneOf" or "anyOf"))
                continue;
            string pointer = detail.InstanceLocation.ToString();
            bool onName = schemaPath.Contains("propertyNames");
            foreach (string keyword in detail.Errors.Keys)
            {
                string effective = keyword.Length == 0 && schemaPath.Count > 0 ? schemaPath[^1] : keyword;
                failures.Add((pointer, effective, onName));
            }
        }

        // A value of the wrong type fails its other keywords too; the type is what to fix.
        var typed = new HashSet<string>(
            failures.Where(f => f.Keyword == "type" && !f.OnName).Select(f => f.Pointer), StringComparer.Ordinal);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach ((string pointer, string keyword, bool onName) in failures)
        {
            if (tree.Reported.Contains(pointer) || (typed.Contains(pointer) && keyword != "type" && !onName))
                continue;
            IEnumerable<ConfigProblem> problems = onName
                ? [Name(pointer, tree)]
                : keyword == "additionalProperties"
                    ? [new(tree.KeyAt(pointer), UnknownKey(Parent(pointer), ConfigPaths.Segments(pointer)[^1]))]
                    : keyword == "required"
                        ? Required(pointer, tree)
                        : [Keyword(pointer, keyword, tree)];
            foreach (ConfigProblem problem in problems)
            {
                if (seen.Add($"{problem.Position}|{problem.Message}"))
                    yield return problem;
            }
        }
    }

    private static IEnumerable<ConfigProblem> Required(string pointer, YamlTree tree)
    {
        IReadOnlyList<string> path = ConfigPaths.Segments(pointer);
        if (ConfigSchema.NodeAt(path)?["required"] is not JsonArray required
            || Instance(tree.Root, path) is not JsonObject instance)
        {
            yield break;
        }

        string name = ConfigPaths.Display(path);
        foreach (string missing in required.Select(r => r!.GetValue<string>()).Where(r => !instance.ContainsKey(r)))
        {
            yield return new(tree.ValueAt(pointer), (path, missing) switch
            {
                ([], "schemaVersion") => "schemaVersion is missing; start the file with schemaVersion: \"1.0\"",
                (["suppressions", _], "reason") => "suppression has no reason",
                _ => $"{name} has no '{missing}'",
            });
        }
    }

    private static List<string> Parent(string pointer)
    {
        IReadOnlyList<string> path = ConfigPaths.Segments(pointer);
        return [.. path.Take(path.Count - 1)];
    }

    private static ConfigProblem Name(string pointer, YamlTree tree)
    {
        IReadOnlyList<string> path = ConfigPaths.Segments(pointer);
        string key = path[^1];
        JsonObject? names = ConfigSchema.Resolve(ConfigSchema.NodeAt(Parent(pointer))?["propertyNames"] as JsonObject);
        return new(tree.KeyAt(pointer), NotA(key, names));
    }

    private static ConfigProblem Keyword(string pointer, string keyword, YamlTree tree)
    {
        IReadOnlyList<string> path = ConfigPaths.Segments(pointer);
        JsonObject? node = ConfigSchema.NodeAt(path);
        JsonNode? instance = Instance(tree.Root, path);
        string name = ConfigPaths.Display(path);
        string message = keyword switch
        {
            "type" => TypeMessage(name, node, instance),
            "enum" => NotA(Text(instance), node),
            "minItems" => $"{name} is empty; list at least one {ConfigSchema.Resolve(node?["items"] as JsonObject)?["title"] ?? "entry"}",
            "minimum" or "maximum" => $"{name} is {Text(instance)}; use a number from {node?["minimum"]} to {node?["maximum"]}",
            "minLength" => IsReason(path) ? "suppression has no reason" : $"{name} is empty",
            "maxLength" => $"{name} is longer than {node?["maxLength"]} characters",
            "pattern" => PatternMessage(path, node, instance),
            _ => $"{name} is not valid",
        };

        return new(tree.ValueAt(pointer), message);
    }

    private static string TypeMessage(string name, JsonObject? node, JsonNode? instance)
    {
        if (instance is null)
            return $"{name} has no value";
        string expected = node?["type"]?.GetValue<string>() switch
        {
            "object" => "a mapping",
            "array" => "a list",
            "integer" => "a whole number",
            _ => "a string",
        };
        string actual = instance.GetValueKind() switch
        {
            JsonValueKind.Object => "a mapping",
            JsonValueKind.Array => "a list",
            JsonValueKind.Number => "a number",
            _ => $"'{Text(instance)}'",
        };
        if (expected == "a whole number" && instance.GetValueKind() == JsonValueKind.String)
            actual = $"the quoted string '{Text(instance)}'";
        return $"{name} must be {expected}, not {actual}";
    }

    private static string PatternMessage(IReadOnlyList<string> path, JsonObject? node, JsonNode? instance)
    {
        if (IsReason(path))
            return "suppression has no reason";
        if (path is ["schemaVersion"])
            return $"'{Text(instance)}' is not a schema version; write \"major.minor\", such as \"1.0\"";
        return NotA(Text(instance), node);
    }

    private static bool IsReason(IReadOnlyList<string> path) => path is ["suppressions", _, "reason"];

    // "'warm' is not a level; use off, info, warn or block".
    private static string NotA(string value, JsonObject? node)
    {
        string title = node?["title"]?.GetValue<string>() ?? "valid value";
        if (node?["enum"] is JsonArray values)
            return $"'{value}' is not a {title}; use {JoinOr([.. values.Select(v => v!.GetValue<string>())])}";
        if (string.Equals(title, "rule ID", StringComparison.Ordinal))
            return $"'{value}' is not a rule ID; write XP and three digits, such as XP001";
        return $"'{value}' is not a {title}";
    }

    private static string JoinOr(IReadOnlyList<string> values) =>
        values.Count == 1 ? values[0] : string.Join(", ", values.Take(values.Count - 1)) + " or " + values[^1];

    private static string Text(JsonNode? node) => node switch
    {
        null => "null",
        JsonValue value when value.GetValueKind() == JsonValueKind.String => value.GetValue<string>(),
        JsonValue value => value.ToJsonString(),
        _ => node.ToJsonString(),
    };

    /// <summary>The instance node at a path; null when absent.</summary>
    /// <param name="root">The root.</param>
    /// <param name="path">The path.</param>
    /// <returns>The node.</returns>
    internal static JsonNode? Instance(JsonNode? root, IReadOnlyList<string> path)
    {
        JsonNode? node = root;
        foreach (string segment in path)
        {
            node = node switch
            {
                JsonObject obj => obj[segment],
                JsonArray array when int.TryParse(segment, NumberStyles.None, CultureInfo.InvariantCulture, out int i)
                    && i < array.Count => array[i],
                _ => null,
            };
        }

        return node;
    }

    private static int EditDistance(string a, string b)
    {
        int[] previous = [.. Enumerable.Range(0, b.Length + 1)];
        int[] current = new int[b.Length + 1];
        for (int i = 1; i <= a.Length; i++)
        {
            current[0] = i;
            for (int j = 1; j <= b.Length; j++)
            {
                int substitution = previous[j - 1] + (a[i - 1] == b[j - 1] ? 0 : 1);
                current[j] = Math.Min(Math.Min(previous[j] + 1, current[j - 1] + 1), substitution);
            }

            (previous, current) = (current, previous);
        }

        return previous[b.Length];
    }
}
